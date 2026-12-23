namespace Agent.Core.Llm;

/// <summary>
/// 模型发起的一次工具调用请求。
/// </summary>
/// <param name="Id">调用 ID，回传工具结果时用于关联。</param>
/// <param name="Name">工具名称。</param>
/// <param name="Arguments">调用参数（JSON 文本，由模型生成）。</param>
public sealed record ToolCall(string Id, string Name, string Arguments);
