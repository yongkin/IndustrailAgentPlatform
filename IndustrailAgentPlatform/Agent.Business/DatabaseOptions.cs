using MySqlConnector;

namespace Agent.Business;

/// <summary>
/// WCS 数据库（MySQL）连接与表名配置，对应配置节 "Database"。
/// </summary>
public sealed class DatabaseOptions
{
    /// <summary>配置节名称。</summary>
    public const string SectionName = "Database";

    /// <summary>数据库主机地址。</summary>
    public string Host { get; set; } = "localhost";

    /// <summary>数据库端口。</summary>
    public int Port { get; set; } = 3306;

    /// <summary>数据库名称。</summary>
    public string Database { get; set; } = string.Empty;

    /// <summary>登录用户名。</summary>
    public string User { get; set; } = string.Empty;

    /// <summary>登录密码。</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>设备状态表名（wcsCrn：堆垛机表）。</summary>
    public string Table { get; set; } = "wcsCrn";

    /// <summary>设备报警表名（log_alarm：报警记录表）。</summary>
    public string AlarmTable { get; set; } = "log_alarm";

    /// <summary>当前任务表名（wcstask：WCS 当前任务表）。</summary>
    public string TaskTable { get; set; } = "wcstask";

    /// <summary>历史任务表名（bakwcstask：WCS 历史任务归档表）。</summary>
    public string TaskHistoryTable { get; set; } = "bakwcstask";

    /// <summary>任务类型字典表名（wcsordertype：任务类型编码、名称与出入库标识）。</summary>
    public string TaskTypeTable { get; set; } = "wcsordertype";

    /// <summary>库存表名（wcsstockloc：货位库存表）。</summary>
    public string InventoryTable { get; set; } = "wcsstockloc";

    /// <summary>单次查询返回的最大记录数。</summary>
    public int QueryLimit { get; set; } = 20;

    /// <summary>构造 MySqlConnector 连接字符串（由连接字符串构造器负责转义）。</summary>
    public string BuildConnectionString()
    {
        var builder = new MySqlConnectionStringBuilder
        {
            Server = Host,
            Port = (uint)Port,
            Database = Database,
            UserID = User,
            Password = Password,
            CharacterSet = "utf8mb4",
            ConnectionTimeout = 5,
            DefaultCommandTimeout = 10,
        };
        return builder.ConnectionString;
    }
}
