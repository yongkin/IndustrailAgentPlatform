using Agent.Core.Llm;

namespace Agent.Providers.Llm;

/// <summary>
/// 粗略 Token 估算：CJK 字符约 1 Token/字，其余字符约 4 字符/Token。
/// 仅在接口未返回 usage 时作为兜底，结果不能用于计费。
/// </summary>
internal static class TokenEstimator
{
    /// <summary>每条消息的角色与分隔符开销。</summary>
    private const int MessageOverhead = 4;

    public static int Estimate(IReadOnlyList<ChatMessage> messages)
    {
        var total = 0;
        foreach (var message in messages)
        {
            total += EstimateText(message.Content) + MessageOverhead;
        }

        return total;
    }

    public static int EstimateText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        double tokens = 0;
        foreach (var ch in text)
        {
            tokens += ch >= 0x2E80 ? 1.0 : 0.25;
        }

        return (int)Math.Ceiling(tokens);
    }
}
