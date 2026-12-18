using Agent.Core.FaultAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Agent.Runtime.FaultAnalysis;

/// <summary>
/// 故障分析 Agent 的依赖注入注册入口。
/// </summary>
public static class FaultAnalysisServiceCollectionExtensions
{
    /// <summary>
    /// 注册 <see cref="IFaultAnalysisAgent"/>（瞬态：每次请求独立解析 ILLMClient）。
    /// 需先通过 AddLlmClient 注册 ILLMClient。
    /// </summary>
    public static IServiceCollection AddFaultAnalysisAgent(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // 启动时即加载提示词文件，文件缺失或为空时快速失败，而不是等到首次请求。
        _ = FaultAnalysisPrompts.SystemPrompt;

        services.AddTransient<IFaultAnalysisAgent, FaultAnalysisAgent>();

        return services;
    }
}
