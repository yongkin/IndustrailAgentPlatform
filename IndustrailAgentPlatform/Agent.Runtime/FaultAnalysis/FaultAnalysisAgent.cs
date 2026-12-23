using System.Text.Json;
using Agent.Core.Agents;
using Agent.Core.FaultAnalysis;
using Agent.Core.Llm;
using Agent.Runtime.Agents;
using Microsoft.Extensions.Logging;

namespace Agent.Runtime.FaultAnalysis;

/// <summary>
/// 设备故障分析 Agent：使用专用 System Prompt 调用大模型，支持工具调用（function calling），
/// 并把最终回复解析为结构化结果。
/// 通过 <see cref="IAgentRuntime"/> 运行：每次分析按定义创建一个独立的运行实例，
/// 系统提示词、工具列表与消息历史互不影响。
/// </summary>
public sealed class FaultAnalysisAgent : IFaultAnalysisAgent
{
    /// <summary>
    /// 故障分析 Agent 定义：定义（不可变配置）与运行实例分离。
    /// 工具名称与 Agent.Business 中注册的工具名称保持一致（Runtime 不直接引用业务模块）。
    /// </summary>
    private static readonly AgentDefinition Definition = new()
    {
        Id = "fault-analysis",
        Name = "设备故障分析 Agent",
        Description = "根据设备报警信息分析故障现象、根本原因、排查建议并评估风险等级。",
        SystemPrompt = FaultAnalysisPrompts.SystemPrompt,
        Tools =
        [
            "query_device_status",
            "GetDeviceAlarm",
            "GetTaskStatus",
            "GetInventory",
            "CreateWcsTask",
        ],
        MaxToolRounds = 5,
    };

    /// <summary>允许的风险等级取值。</summary>
    private static readonly HashSet<string> AllowedRiskLevels =
        new(StringComparer.OrdinalIgnoreCase) { "LOW", "MEDIUM", "HIGH", "CRITICAL" };

    private readonly IAgentRuntime _agentRuntime;
    private readonly ILogger<FaultAnalysisAgent> _logger;

    /// <summary>初始化 Agent。</summary>
    public FaultAnalysisAgent(
        IAgentRuntime agentRuntime,
        ILogger<FaultAnalysisAgent> logger)
    {
        _agentRuntime = agentRuntime ?? throw new ArgumentNullException(nameof(agentRuntime));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<FaultAnalysisResult> AnalyzeAsync(
        FaultAnalysisInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Validate(input);

        // 通过运行时按定义创建独立实例并执行，任务结束后由运行时回收实例。
        var execution = await _agentRuntime.ExecuteAsync(
            new AgentExecutionRequest
            {
                Definition = Definition,
                Request = new AgentRequest { Input = FaultAnalysisPrompts.BuildUserPrompt(input) },
            },
            cancellationToken).ConfigureAwait(false);

        var result = ParseResult(execution.Content);
        _logger.LogInformation(
            "故障分析完成：设备={Device}，报警={AlarmCode}，风险等级={RiskLevel}，工具调用 {ToolCalls} 次，输入 {InputTokens} tokens，输出 {OutputTokens} tokens，耗时 {ElapsedMs}ms",
            input.DeviceName,
            input.AlarmCode,
            result.RiskLevel,
            execution.ToolCallCount,
            execution.Usage.InputTokens,
            execution.Usage.OutputTokens,
            (long)execution.Duration.TotalMilliseconds);

        return result;
    }

    private static void Validate(FaultAnalysisInput input)
    {
        ValidateField(input.DeviceName, nameof(input.DeviceName));
        ValidateField(input.AlarmCode, nameof(input.AlarmCode));
        ValidateField(input.AlarmTime, nameof(input.AlarmTime));
        ValidateField(input.DeviceStatus, nameof(input.DeviceStatus));
        if (!string.IsNullOrWhiteSpace(input.AlarmDescription))
        {
            ValidateField(input.AlarmDescription, nameof(input.AlarmDescription));
        }
    }

    private static void ValidateField(string value, string fieldName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, fieldName);
        if (value.Length > FaultAnalysisPrompts.MaxFieldLength)
        {
            throw new ArgumentException($"{fieldName} 长度不能超过 {FaultAnalysisPrompts.MaxFieldLength} 个字符。", fieldName);
        }
    }

    private static FaultAnalysisResult ParseResult(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new LlmResponseException("大模型返回内容为空，无法解析故障分析结果。");
        }

        // 模型可能违反要求输出代码块或前后缀，截取首个 { 到最后一个 } 之间的内容再解析。
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            throw new LlmResponseException("故障分析结果中未找到 JSON 内容。");
        }

        FaultAnalysisResult? result;
        try
        {
            result = JsonSerializer.Deserialize<FaultAnalysisResult>(content[start..(end + 1)], FaultAnalysisPrompts.JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new LlmResponseException($"故障分析结果不是合法 JSON 或与 Schema 不符：{ex.Message}", ex);
        }

        if (result is null)
        {
            throw new LlmResponseException("故障分析结果为空。");
        }

        ValidateResult(result);
        return result;
    }

    /// <summary>
    /// 验证模型返回结果：必填字段缺失或字段取值不符合 Schema 时抛出 <see cref="LlmResponseException"/>，
    /// 由上层转换为 502 响应，不会导致程序崩溃。
    /// </summary>
    private static void ValidateResult(FaultAnalysisResult result)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(result.DeviceCode))
        {
            missing.Add(nameof(result.DeviceCode));
        }
        if (string.IsNullOrWhiteSpace(result.FaultDescription))
        {
            missing.Add(nameof(result.FaultDescription));
        }
        if (string.IsNullOrWhiteSpace(result.RootCause))
        {
            missing.Add(nameof(result.RootCause));
        }
        if (string.IsNullOrWhiteSpace(result.RiskLevel))
        {
            missing.Add(nameof(result.RiskLevel));
        }
        if (missing.Count > 0)
        {
            throw new LlmResponseException($"故障分析结果缺少必填字段：{string.Join("、", missing)}。");
        }

        if (!AllowedRiskLevels.Contains(result.RiskLevel.Trim()))
        {
            throw new LlmResponseException(
                $"故障分析结果 RiskLevel 取值非法：{result.RiskLevel}（允许值：LOW、MEDIUM、HIGH、CRITICAL）。");
        }

        // 规范化字段：去除首尾空白、风险等级统一大写；suggestions 为 null 时归一化为空列表。
        result.DeviceCode = result.DeviceCode.Trim();
        result.FaultDescription = result.FaultDescription.Trim();
        result.RootCause = result.RootCause.Trim();
        result.RiskLevel = result.RiskLevel.Trim().ToUpperInvariant();
        result.Suggestions ??= [];
        result.Suggestions.RemoveAll(string.IsNullOrWhiteSpace);
    }
}
