using System.Text.Json;
using System.Text.Json.Serialization;

namespace Agent.Providers.Llm;

/// <summary>OpenAI 兼容 Chat Completions 请求体。</summary>
internal sealed class ChatCompletionRequest
{
    [JsonPropertyName("model")]
    public required string Model { get; init; }

    [JsonPropertyName("messages")]
    public required IReadOnlyList<ChatCompletionMessage> Messages { get; init; }

    [JsonPropertyName("temperature")]
    public double? Temperature { get; init; }

    [JsonPropertyName("max_tokens")]
    public int? MaxTokens { get; init; }

    /// <summary>暴露给模型的工具定义；为 null 时不发送该字段。</summary>
    [JsonPropertyName("tools")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ChatCompletionTool>? Tools { get; init; }
}

/// <summary>Chat Completions 消息体（请求与响应共用）。</summary>
internal sealed class ChatCompletionMessage
{
    [JsonPropertyName("role")]
    public required string Role { get; init; }

    /// <summary>消息文本；assistant 仅发起工具调用时可为 null。</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; init; }

    /// <summary>assistant 发起的工具调用列表（请求消息使用）。</summary>
    [JsonPropertyName("tool_calls")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ChatCompletionToolCall>? ToolCalls { get; init; }

    /// <summary>工具结果消息对应的调用 ID（仅 tool 角色消息使用）。</summary>
    [JsonPropertyName("tool_call_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolCallId { get; init; }
}

/// <summary>消息或响应中的一次工具调用。</summary>
internal sealed class ChatCompletionToolCall
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }

    [JsonPropertyName("type")]
    public string Type { get; init; } = "function";

    [JsonPropertyName("function")]
    public ChatCompletionFunctionCall? Function { get; init; }
}

/// <summary>工具调用的函数名称与参数。</summary>
internal sealed class ChatCompletionFunctionCall
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("arguments")]
    public string? Arguments { get; init; }
}

/// <summary>请求中暴露给模型的工具定义。</summary>
internal sealed class ChatCompletionTool
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "function";

    [JsonPropertyName("function")]
    public required ChatCompletionFunctionDefinition Function { get; init; }
}

/// <summary>工具的 JSON Schema 定义。</summary>
internal sealed class ChatCompletionFunctionDefinition
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("parameters")]
    public JsonElement? Parameters { get; init; }
}

/// <summary>OpenAI 兼容 Chat Completions 响应体。</summary>
internal sealed class ChatCompletionResponse
{
    [JsonPropertyName("model")]
    public string? Model { get; init; }

    [JsonPropertyName("choices")]
    public List<ChatCompletionChoice>? Choices { get; init; }

    [JsonPropertyName("usage")]
    public ChatCompletionUsage? Usage { get; init; }
}

/// <summary>Chat Completions 响应中的单个候选结果。</summary>
internal sealed class ChatCompletionChoice
{
    [JsonPropertyName("message")]
    public ChatCompletionMessage? Message { get; init; }

    [JsonPropertyName("finish_reason")]
    public string? FinishReason { get; init; }
}

/// <summary>Chat Completions 响应中的 Token 用量。</summary>
internal sealed class ChatCompletionUsage
{
    [JsonPropertyName("prompt_tokens")]
    public int PromptTokens { get; init; }

    [JsonPropertyName("completion_tokens")]
    public int CompletionTokens { get; init; }
}
