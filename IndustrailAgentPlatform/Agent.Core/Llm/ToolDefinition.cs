namespace Agent.Core.Llm;

/// <summary>
/// 暴露给大模型的工具定义（遵循 OpenAI function calling 协议）。
/// </summary>
public sealed record ToolDefinition
{
    /// <summary>工具名称，模型在 tool_calls 中通过该名称发起调用。</summary>
    public required string Name { get; init; }

    /// <summary>工具用途描述，帮助模型判断何时调用。</summary>
    public required string Description { get; init; }

    /// <summary>参数 JSON Schema 文本。</summary>
    public required string ParametersJson { get; init; }
}
