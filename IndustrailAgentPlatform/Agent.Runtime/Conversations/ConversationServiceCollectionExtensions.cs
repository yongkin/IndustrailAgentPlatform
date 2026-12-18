using Agent.Core.Conversations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Agent.Runtime.Conversations;

/// <summary>
/// 会话管理器的依赖注入注册入口。
/// </summary>
public static class ConversationServiceCollectionExtensions
{
    /// <summary>
    /// 注册 <see cref="IConversationManager"/>（进程内内存实现，单例，会话表全局共享），
    /// 配置取自配置文件的 "Conversation" 节。需先通过 AddLlmClient 注册 ILLMClient。
    /// </summary>
    public static IServiceCollection AddConversationManager(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<ConversationOptions>()
            .Bind(configuration.GetSection(ConversationOptions.SectionName))
            .Validate(o => o.MaxHistoryMessages > 0, "Conversation:MaxHistoryMessages 必须大于 0。")
            .Validate(o => o.MaxSessions > 0, "Conversation:MaxSessions 必须大于 0。")
            .ValidateOnStart();

        services.AddSingleton<IConversationManager, ConversationManager>();

        return services;
    }
}
