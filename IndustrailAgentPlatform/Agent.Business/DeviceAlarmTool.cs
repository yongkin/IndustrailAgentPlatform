using System.Text;
using Agent.Core.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Agent.Business;

/// <summary>
/// 查询设备报警工具：从 MySQL 的报警表（log_alarm）读取报警记录。
/// 模型通过 deviceId 参数匹配报警来源（Source，支持部分匹配），留空时返回最新报警。
/// 查询失败不抛出异常，而是返回失败的 <see cref="ToolResult"/>，由模型决定后续处理。
/// </summary>
public sealed class DeviceAlarmTool : IAgentTool
{
    /// <summary>工具名称，模型在 tool_calls 中通过该名称调用。</summary>
    public const string ToolName = "GetDeviceAlarm";

    private readonly DatabaseOptions _options;
    private readonly string _quotedTable;
    private readonly ILogger<DeviceAlarmTool> _logger;

    /// <summary>初始化工具。</summary>
    public DeviceAlarmTool(IOptions<DatabaseOptions> options, ILogger<DeviceAlarmTool> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options.Value;
        _quotedTable = DatabaseToolSupport.QuoteIdentifier(_options.AlarmTable, nameof(_options.AlarmTable));
    }

    /// <inheritdoc />
    public string Name => ToolName;

    /// <inheritdoc />
    public string Description =>
        "查询 WCS 数据库中的设备报警记录，返回报警时间、报警来源、报警内容、报警值、持续时长、" +
        "严重等级、子报警类型及备注。当需要确认设备当前或历史报警信息时，调用此工具。";

    /// <inheritdoc />
    public string ParametersJson => """
        {
          "type": "object",
          "properties": {
            "deviceId": {
              "type": "string",
              "description": "报警来源编码（例如 7001101），支持部分匹配；不确定时留空，返回最新的报警记录"
            }
          },
          "required": []
        }
        """;

    /// <inheritdoc />
    public async Task<ToolResult> ExecuteAsync(string argumentsJson, CancellationToken cancellationToken = default)
    {
        string? deviceId;
        try
        {
            var arguments = DatabaseToolSupport.ParseArguments(argumentsJson);
            deviceId = DatabaseToolSupport.GetOptionalArgument(arguments, "deviceId");
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning("设备报警工具参数无效：{Message}", ex.Message);
            return ToolResult.Fail(ToolErrorCodes.InvalidArgument, ex.Message);
        }

        try
        {
            var alarms = await QueryAsync(deviceId, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("设备报警查询完成：deviceId={DeviceId}，返回 {Count} 条", deviceId, alarms.Count);
            return ToolResult.Ok(new DeviceAlarmQueryResult
            {
                Found = alarms.Count > 0,
                Count = alarms.Count,
                Alarms = alarms,
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 数据库不可用等异常不中断流程：把错误信息回传给模型，由模型继续处理。
            _logger.LogError(ex, "设备报警查询失败：deviceId={DeviceId}", deviceId);
            return ToolResult.Fail(ToolErrorCodes.DatabaseError, $"查询设备报警失败：{ex.Message}");
        }
    }

    private async Task<List<DeviceAlarm>> QueryAsync(string? deviceId, CancellationToken cancellationToken)
    {
        var sql = new StringBuilder();
        sql.Append("SELECT `ID`, `StartTime`, `Source`, `ConditionID`, `AlarmText`, `AlarmValue`, `Duration`, `Severity`, `SubAlarmType`, `REMARK` ");
        sql.Append($"FROM {_quotedTable} ");
        if (deviceId is not null)
        {
            // 参数值一律走参数化查询，仅表名来自配置（已校验并加反引号）。
            sql.Append("WHERE `Source` LIKE @keyword ");
        }
        sql.Append("ORDER BY `StartTime` DESC, `ID` DESC LIMIT @limit");

        await using var connection = await DatabaseToolSupport.OpenConnectionAsync(_options, cancellationToken).ConfigureAwait(false);
        await using var command = new MySqlCommand(sql.ToString(), connection);
        if (deviceId is not null)
        {
            command.Parameters.AddWithValue("@keyword", $"%{deviceId}%");
        }
        command.Parameters.AddWithValue("@limit", _options.QueryLimit);

        var alarms = new List<DeviceAlarm>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            alarms.Add(new DeviceAlarm
            {
                Id = DatabaseToolSupport.GetNullableInt32(reader, "ID"),
                StartTime = DatabaseToolSupport.GetNullableDateTimeText(reader, "StartTime"),
                Source = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "Source")),
                ConditionId = DatabaseToolSupport.GetNullableInt32(reader, "ConditionID"),
                AlarmText = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "AlarmText")),
                AlarmValue = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "AlarmValue")),
                Duration = DatabaseToolSupport.GetNullableInt32(reader, "Duration"),
                Severity = DatabaseToolSupport.GetNullableInt32(reader, "Severity"),
                SubAlarmType = DatabaseToolSupport.GetNullableInt32(reader, "SubAlarmType"),
                Remark = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "REMARK")),
            });
        }

        return alarms;
    }

    /// <summary>工具结果外层结构。</summary>
    private sealed record DeviceAlarmQueryResult
    {
        public bool Found { get; init; }

        public int Count { get; init; }

        public IReadOnlyList<DeviceAlarm> Alarms { get; init; } = [];
    }

    /// <summary>单条设备报警（字段来自 log_alarm 表）。</summary>
    private sealed record DeviceAlarm
    {
        public int? Id { get; init; }

        public string? StartTime { get; init; }

        public string? Source { get; init; }

        public int? ConditionId { get; init; }

        public string? AlarmText { get; init; }

        public string? AlarmValue { get; init; }

        public int? Duration { get; init; }

        public int? Severity { get; init; }

        public int? SubAlarmType { get; init; }

        public string? Remark { get; init; }
    }
}
