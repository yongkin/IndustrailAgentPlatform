using System.Text.Json;
using Agent.Core.FaultAnalysis;
using Agent.Core.Llm;
using Microsoft.Extensions.Logging;

namespace Agent.Runtime.FaultAnalysis;

/// <summary>
/// 设备故障分析 Agent：使用专用 System Prompt 调用大模型，并把回复解析为结构化结果。
/// 注册为瞬态服务：每次请求独占一个 ILLMClient 实例，覆盖 SystemPrompt 不会影响其它请求。
/// </summary>
public sealed class FaultAnalysisAgent : IFaultAnalysisAgent
{
    private readonly ILLMClient _llmClient;
    private readonly ILogger<FaultAnalysisAgent> _logger;

    /// <summary>初始化 Agent。</summary>
    public FaultAnalysisAgent(ILLMClient llmClient, ILogger<FaultAnalysisAgent> logger)
    {
        _llmClient = llmClient ?? throw new ArgumentNullException(nameof(llmClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        // 使用故障分析专用 System Prompt（运行时从文件加载并缓存）。
        // Agent 为瞬态服务，设置只作用于本实例持有的 ILLMClient，不影响其它请求。
        _llmClient.SystemPrompt = FaultAnalysisPrompts.SystemPrompt;
    }

    /// <inheritdoc />
    public async Task<FaultAnalysisResult> AnalyzeAsync(
        FaultAnalysisInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Validate(input);

        var reply = await _llmClient
            .SendAsync(FaultAnalysisPrompts.BuildUserPrompt(input), cancellationToken)
            .ConfigureAwait(false);

        var result = ParseResult(reply.Content);

        _logger.LogInformation(
            "故障分析完成：设备={Device}，报警={AlarmCode}，风险等级={RiskLevel}，可信度={Confidence}，输入 {InputTokens} tokens，输出 {OutputTokens} tokens，耗时 {ElapsedMs}ms",
            input.DeviceName,
            input.AlarmCode,
            result.RiskLevel,
            result.Confidence,
            reply.Usage.InputTokens,
            reply.Usage.OutputTokens,
            (long)reply.Duration.TotalMilliseconds);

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
        // 模型可能违反要求输出代码块或前后缀，截取首个 { 到最后一个 } 之间的内容再解析。
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            throw new LlmResponseException("故障分析结果中未找到 JSON 内容。");
        }

        try
        {
            return JsonSerializer.Deserialize<FaultAnalysisResult>(content[start..(end + 1)], FaultAnalysisPrompts.JsonOptions)
                ?? throw new LlmResponseException("故障分析结果为空。");
        }
        catch (JsonException ex)
        {
            throw new LlmResponseException($"故障分析结果不是合法 JSON：{ex.Message}", ex);
        }
    }
}
