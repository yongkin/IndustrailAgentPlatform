namespace Agent.Core.Llm;

/// <summary>
/// 大模型返回的回复。
/// </summary>
public sealed record ChatReply
{
    /// <summary>回复文本内容。</summary>
    public required string Content { get; init; }

    /// <summary>实际处理本次请求的模型名称。</summary>
    public required string Model { get; init; }

    /// <summary>
    /// 结束原因，如 stop、length、content_filter；接口未返回时为 null。
    /// </summary>
    public string? FinishReason { get; init; }

    /// <summary>本次调用的 Token 用量。</summary>
    public required TokenUsage Usage { get; init; }

    /// <summary>请求耗时。</summary>
    public TimeSpan Duration { get; init; }
}
