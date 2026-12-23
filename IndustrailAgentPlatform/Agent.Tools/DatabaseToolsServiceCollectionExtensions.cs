using Agent.Business;
using Agent.Core.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Agent.Tools;

/// <summary>
/// WCS 数据库工具（设备状态、设备报警、任务状态、库存、创建任务）的注册入口：
/// 注册 Agent.Business 中的工具实现以及负责执行的 <see cref="IToolExecutor"/>。
/// </summary>
public static class DatabaseToolsServiceCollectionExtensions
{
    /// <summary>
    /// 注册所有 WCS 数据库工具（<see cref="IAgentTool"/>），
    /// 数据库连接与表名配置取自配置文件的 "Database" 节。
    /// </summary>
    public static IServiceCollection AddDatabaseTools(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Host), "Database:Host 不能为空。")
            .Validate(o => o.Port is > 0 and <= 65535, "Database:Port 必须在 1-65535 之间。")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Database), "Database:Database 不能为空。")
            .Validate(o => !string.IsNullOrWhiteSpace(o.User), "Database:User 不能为空。")
            .Validate(o => IsValidTableName(o.Table), "Database:Table 只能是字母、数字和下划线组成的表名。")
            .Validate(o => IsValidTableName(o.AlarmTable), "Database:AlarmTable 只能是字母、数字和下划线组成的表名。")
            .Validate(o => IsValidTableName(o.TaskTable), "Database:TaskTable 只能是字母、数字和下划线组成的表名。")
            .Validate(o => IsValidTableName(o.TaskHistoryTable), "Database:TaskHistoryTable 只能是字母、数字和下划线组成的表名。")
            .Validate(o => IsValidTableName(o.TaskTypeTable), "Database:TaskTypeTable 只能是字母、数字和下划线组成的表名。")
            .Validate(o => IsValidTableName(o.InventoryTable), "Database:InventoryTable 只能是字母、数字和下划线组成的表名。")
            .Validate(o => o.QueryLimit is > 0 and <= 200, "Database:QueryLimit 取值范围为 1-200。")
            .ValidateOnStart();

        services.AddSingleton<IAgentTool, DeviceStatusTool>();
        services.AddSingleton<IAgentTool, DeviceAlarmTool>();
        services.AddSingleton<IAgentTool, TaskStatusTool>();
        services.AddSingleton<IAgentTool, InventoryTool>();
        services.AddSingleton<IAgentTool, CreateWcsTaskTool>();

        // 工具执行器：持有已注册的工具，负责按名称执行并组装回传模型的 JSON。
        services.AddSingleton<IToolExecutor, ToolExecutor>();

        return services;
    }

    private static bool IsValidTableName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.All(c => char.IsLetterOrDigit(c) || c == '_');
}
