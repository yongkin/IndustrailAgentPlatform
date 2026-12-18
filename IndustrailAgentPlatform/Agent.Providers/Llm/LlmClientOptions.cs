namespace Agent.Providers.Llm;

/// <summary>
/// OpenAI 兼容接口的连接与生成参数，对应配置节 "Llm"。
/// </summary>
public sealed class LlmClientOptions
{
    /// <summary>配置节名称。</summary>
    public const string SectionName = "Llm";

    /// <summary>接口根地址，例如 https://api.deepseek.com/v1，客户端会拼接 /chat/completions。</summary>
    public string BaseUrl { get; set; } = "https://api.deepseek.com/v1";

    /// <summary>API 密钥，以 Bearer 方式发送；本地无鉴权服务可留空。</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>模型名称，例如 deepseek-chat、deepseek-reasoner。</summary>
    public string Model { get; set; } = "deepseek-chat";

    /// <summary>默认 System Prompt，可通过 ILLMClient.SystemPrompt 在运行时覆盖。</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>采样温度，null 表示不发送该参数。</summary>
    public double? Temperature { get; set; } = 0.7;

    /// <summary>单次回复的最大 Token 数，null 表示不发送该参数。</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>单次请求超时时间。</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);

    /// <summary>瞬时故障（超时、429、5xx）的最大重试次数。</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>重试的首次退避时间，之后按指数退避递增。</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>接口未返回 usage 时是否按字符数估算 Token。</summary>
    public bool EstimateUsageWhenMissing { get; set; } = true;
}
