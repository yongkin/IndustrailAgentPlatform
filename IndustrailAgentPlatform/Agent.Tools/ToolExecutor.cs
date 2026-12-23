using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Agent.Core.Llm;
using Agent.Core.Tools;
using Microsoft.Extensions.Logging;

namespace Agent.Tools;

/// <summary>
/// 工具执行器：持有已注册的 <see cref="IAgentTool"/>，负责按名称执行工具，
/// 并把工具统一返回的 <see cref="ToolResult"/> 转换为回传大模型的 JSON 文本。
/// </summary>
public sealed class ToolExecutor : IToolExecutor
{
    /// <summary>回传模型的 JSON 选项：snake_case 字段名、忽略 null 字段、保留中文原文。</summary>
    private static readonly JsonSerializerOptions ResultSerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IReadOnlyDictionary<string, IAgentTool> _tools;
    private readonly IReadOnlyList<ToolDefinition> _definitions;
    private readonly ILogger<ToolExecutor> _logger;

    /// <summary>初始化执行器，保存已注册的工具及其定义。</summary>
    public ToolExecutor(IEnumerable<IAgentTool> tools, ILogger<ToolExecutor> logger)
    {
        ArgumentNullException.ThrowIfNull(tools);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        var registered = tools.ToList();
        _tools = registered.ToDictionary(tool => tool.Name, StringComparer.OrdinalIgnoreCase);
        _definitions = registered.Select(tool => tool.ToDefinition()).ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<ToolDefinition> GetDefinitions() => _definitions;

    /// <inheritdoc />
    public async Task<string> ExecuteAsync(string toolName, string argumentsJson, CancellationToken cancellationToken = default)
    {
        if (!_tools.TryGetValue(toolName, out var tool))
        {
            _logger.LogWarning("请求了未注册的工具：{Tool}", toolName);
            return SerializeResult(ToolResult.Fail(ToolErrorCodes.ToolNotFound, $"未找到工具：{toolName}"));
        }

        try
        {
            _logger.LogInformation("执行工具 {Tool}，参数：{Arguments}", toolName, argumentsJson);
            var result = await tool.ExecuteAsync(argumentsJson, cancellationToken).ConfigureAwait(false);
            if (result is null)
            {
                return SerializeResult(ToolResult.Fail(ToolErrorCodes.ToolExecutionError, "工具未返回任何结果"));
            }

            if (result.Success)
            {
                _logger.LogInformation("工具 {Tool} 执行成功，结果长度 {Length} 字符", toolName, result.Data?.Length ?? 0);
            }
            else
            {
                _logger.LogWarning(
                    "工具 {Tool} 执行失败：{ErrorCode} {ErrorMessage}",
                    toolName,
                    result.ErrorCode,
                    result.ErrorMessage);
            }

            return SerializeResult(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "工具 {Tool} 执行异常", toolName);
            return SerializeResult(ToolResult.Fail(ToolErrorCodes.ToolExecutionError, $"工具执行异常：{ex.Message}"));
        }
    }

    /// <summary>把统一工具结果转换为回传模型的 JSON：成功时 data 内嵌为 JSON 对象，失败时携带错误码与错误信息。</summary>
    private static string SerializeResult(ToolResult result)
    {
        if (result.Success)
        {
            JsonElement? data = null;
            if (!string.IsNullOrWhiteSpace(result.Data))
            {
                try
                {
                    using var document = JsonDocument.Parse(result.Data);
                    data = document.RootElement.Clone();
                }
                catch (JsonException)
                {
                    // Data 不是合法 JSON 时按原文字符串回传，不能因序列化失败中断流程。
                    return JsonSerializer.Serialize(
                        new ToolSuccessPayload { Success = true, RawData = result.Data },
                        ResultSerializerOptions);
                }
            }

            return JsonSerializer.Serialize(
                new ToolSuccessPayload { Success = true, Data = data },
                ResultSerializerOptions);
        }

        return JsonSerializer.Serialize(
            new ToolFailurePayload
            {
                Success = false,
                ErrorCode = result.ErrorCode,
                ErrorMessage = result.ErrorMessage,
            },
            ResultSerializerOptions);
    }

    private sealed record ToolSuccessPayload
    {
        public bool Success { get; init; }

        public JsonElement? Data { get; init; }

        public string? RawData { get; init; }
    }

    private sealed record ToolFailurePayload
    {
        public bool Success { get; init; }

        public string? ErrorCode { get; init; }

        public string? ErrorMessage { get; init; }
    }
}
