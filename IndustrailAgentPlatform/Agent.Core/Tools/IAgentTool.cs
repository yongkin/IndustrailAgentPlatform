using Agent.Core.Llm;

namespace Agent.Core.Tools;

/// <summary>
/// 可由大模型调用的工具。
/// </summary>
public interface IAgentTool
{
    /// <summary>工具名称，模型在 tool_calls 中通过该名称发起调用。</summary>
    string Name { get; }

    /// <summary>工具用途描述，帮助模型判断何时调用以及如何填写参数。</summary>
    string Description { get; }

    /// <summary>参数 JSON Schema 文本。</summary>
    string ParametersJson { get; }

    /// <summary>提供给大模型的工具定义。</summary>
    ToolDefinition ToDefinition() => new()
    {
        Name = Name,
        Description = Description,
        ParametersJson = ParametersJson,
    };

    /// <summary>
    /// 执行工具。参数为模型生成的 JSON 文本；
    /// 统一返回 <see cref="ToolResult"/>，失败时通过错误码与错误信息说明原因，由模型决定后续处理。
    /// </summary>
    Task<ToolResult> ExecuteAsync(string argumentsJson, CancellationToken cancellationToken = default);
}
