using Agent.Core.Llm;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Agent.Providers.Llm;

/// <summary>
/// 大模型客户端的依赖注入注册入口。
/// </summary>
public static class LlmServiceCollectionExtensions
{
    /// <summary>
    /// 注册 <see cref="ILLMClient"/>，配置取自配置文件的 "Llm" 节。
    /// </summary>
    public static IServiceCollection AddLlmClient(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<LlmClientOptions>()
            .Bind(configuration.GetSection(LlmClientOptions.SectionName))
            .Validate(o => Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out _), "Llm:BaseUrl 必须是合法的绝对地址。")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Model), "Llm:Model 不能为空。")
            .Validate(o => o.Timeout > TimeSpan.Zero, "Llm:Timeout 必须大于 0。")
            .Validate(o => o.MaxRetries is >= 0 and <= 5, "Llm:MaxRetries 取值范围为 0-5。")
            .ValidateOnStart();

        // 超时由客户端按 Llm:Timeout 自行控制，避免 HttpClient 与客户端双重计时。
        services.AddHttpClient<ILLMClient, OpenAiCompatibleLlmClient>()
            .ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan);

        return services;
    }
}
