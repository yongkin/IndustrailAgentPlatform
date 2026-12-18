namespace Agent.Core.Llm;

/// <summary>
/// 一次大模型调用的 Token 用量。
/// </summary>
/// <param name="InputTokens">输入（Prompt）Token 数。</param>
/// <param name="OutputTokens">输出（Completion）Token 数。</param>
public sealed record TokenUsage(int InputTokens, int OutputTokens)
{
    /// <summary>零用量。</summary>
    public static TokenUsage Zero { get; } = new(0, 0);

    /// <summary>输入与输出 Token 之和。</summary>
    public int TotalTokens => InputTokens + OutputTokens;

    /// <summary>
    /// 是否为本地估算值。接口未返回 usage 且启用了估算时为 true。
    /// </summary>
    public bool IsEstimated { get; init; }
}
