using System.Text;
using Agent.Core.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Agent.Business;

/// <summary>
/// 查询设备状态工具：从 MySQL 的堆垛机表（wcsCrn）读取设备实时状态。
/// 模型通过 device_code 参数指定设备编号或设备名称（支持部分匹配），留空时返回全部设备。
/// 查询失败不抛出异常，而是返回失败的 <see cref="ToolResult"/>，由模型决定后续处理。
/// </summary>
public sealed class DeviceStatusTool : IAgentTool
{
    /// <summary>工具名称，模型在 tool_calls 中通过该名称调用。</summary>
    public const string ToolName = "query_device_status";

    /// <summary>CRNSTATUS 状态码含义（来自表字段注释），转换后随结果一并返回给模型。</summary>
    private static readonly IReadOnlyDictionary<int, string> StatusDescriptions = new Dictionary<int, string>
    {
        [1] = "在线状态（自动模式）",
        [2] = "离线状态（自动模式）",
        [3] = "报警状态（自动模式）",
        [4] = "手动模式",
        [5] = "半自动模式",
        [6] = "断线（非任何模式）",
    };

    private readonly DatabaseOptions _options;
    private readonly string _quotedTable;
    private readonly ILogger<DeviceStatusTool> _logger;

    /// <summary>初始化工具。</summary>
    public DeviceStatusTool(IOptions<DatabaseOptions> options, ILogger<DeviceStatusTool> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options.Value;
        _quotedTable = DatabaseToolSupport.QuoteIdentifier(_options.Table, nameof(_options.Table));
    }

    /// <inheritdoc />
    public string Name => ToolName;

    /// <inheritdoc />
    public string Description =>
        "查询 WCS 数据库中堆垛机设备的实时状态，返回设备编号、设备名称、当前状态" +
        "（在线/离线/报警/手动/半自动/断线）、所在库区、行列数、出入库使能、最大任务数、备注及更新时间。" +
        "当故障分析需要确认设备的实时运行状态或设备台账信息时，调用此工具。";

    /// <inheritdoc />
    public string ParametersJson => """
        {
          "type": "object",
          "properties": {
            "device_code": {
              "type": "string",
              "description": "设备编号或设备名称，例如 CRN01、1#堆垛机，支持部分匹配；不确定时留空，返回全部设备状态"
            }
          },
          "required": []
        }
        """;

    /// <inheritdoc />
    public async Task<ToolResult> ExecuteAsync(string argumentsJson, CancellationToken cancellationToken = default)
    {
        string? deviceCode;
        try
        {
            var arguments = DatabaseToolSupport.ParseArguments(argumentsJson);
            deviceCode = DatabaseToolSupport.GetOptionalArgument(arguments, "device_code");
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning("设备状态工具参数无效：{Message}", ex.Message);
            return ToolResult.Fail(ToolErrorCodes.InvalidArgument, ex.Message);
        }

        try
        {
            var devices = await QueryAsync(deviceCode, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("设备状态查询完成：device_code={DeviceCode}，返回 {Count} 条", deviceCode, devices.Count);
            return ToolResult.Ok(new DeviceStatusQueryResult
            {
                Found = devices.Count > 0,
                Count = devices.Count,
                Devices = devices,
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 数据库不可用等异常不中断流程：把错误信息回传给模型，由模型继续处理。
            _logger.LogError(ex, "设备状态查询失败：device_code={DeviceCode}", deviceCode);
            return ToolResult.Fail(ToolErrorCodes.DatabaseError, $"查询设备状态失败：{ex.Message}");
        }
    }

    private async Task<List<DeviceStatus>> QueryAsync(string? deviceCode, CancellationToken cancellationToken)
    {
        var sql = new StringBuilder();
        sql.Append("SELECT `ID`, `CRNNO`, `CRNNAME`, `CRNSTATUS`, `CRNINENABLE`, `CRNOUTENABLE`, `MAXTASKCOUNT`, `TUNNELTYPE`, ");
        sql.Append("`COLCOUNT`, `ROWCOUNT`, `AREANO`, `LOCNO`, `CRNEXECSTATUS`, `CRNMODETYPE`, `REMARK`, `UPDATE_TIME` ");
        sql.Append($"FROM {_quotedTable} ");
        if (deviceCode is not null)
        {
            // 参数值一律走参数化查询，仅表名来自配置（已校验并加反引号）。
            sql.Append("WHERE `CRNNO` LIKE @keyword OR `CRNNAME` LIKE @keyword ");
        }
        sql.Append("ORDER BY `ID` LIMIT @limit");

        await using var connection = await DatabaseToolSupport.OpenConnectionAsync(_options, cancellationToken).ConfigureAwait(false);
        await using var command = new MySqlCommand(sql.ToString(), connection);
        if (deviceCode is not null)
        {
            command.Parameters.AddWithValue("@keyword", $"%{deviceCode}%");
        }
        command.Parameters.AddWithValue("@limit", _options.QueryLimit);

        var devices = new List<DeviceStatus>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var statusCode = DatabaseToolSupport.GetNullableInt32(reader, "CRNSTATUS");
            devices.Add(new DeviceStatus
            {
                Id = reader.GetInt64("ID"),
                DeviceNo = DatabaseToolSupport.GetNullableString(reader, "CRNNO"),
                DeviceName = DatabaseToolSupport.GetNullableString(reader, "CRNNAME"),
                StatusCode = statusCode,
                Status = statusCode is { } code && StatusDescriptions.TryGetValue(code, out var description)
                    ? description
                    : null,
                AreaNo = DatabaseToolSupport.GetNullableString(reader, "AREANO"),
                LocationNo = DatabaseToolSupport.GetNullableString(reader, "LOCNO"),
                RowCount = DatabaseToolSupport.GetNullableInt32(reader, "ROWCOUNT"),
                ColumnCount = DatabaseToolSupport.GetNullableInt32(reader, "COLCOUNT"),
                InboundEnabled = DatabaseToolSupport.GetNullableInt32(reader, "CRNINENABLE"),
                OutboundEnabled = DatabaseToolSupport.GetNullableInt32(reader, "CRNOUTENABLE"),
                MaxTaskCount = DatabaseToolSupport.GetNullableInt32(reader, "MAXTASKCOUNT"),
                TunnelType = DatabaseToolSupport.GetNullableInt32(reader, "TUNNELTYPE"),
                ExecStatus = DatabaseToolSupport.GetNullableInt32(reader, "CRNEXECSTATUS"),
                ModeType = DatabaseToolSupport.GetNullableInt32(reader, "CRNMODETYPE"),
                Remark = DatabaseToolSupport.GetNullableString(reader, "REMARK"),
                UpdateTime = DatabaseToolSupport.GetNullableDateTime(reader, "UPDATE_TIME"),
            });
        }

        return devices;
    }

    /// <summary>工具结果外层结构。</summary>
    private sealed record DeviceStatusQueryResult
    {
        public bool Found { get; init; }

        public int Count { get; init; }

        public IReadOnlyList<DeviceStatus> Devices { get; init; } = [];
    }

    /// <summary>单台设备状态（字段来自 wcsCrn 表）。</summary>
    private sealed record DeviceStatus
    {
        public long Id { get; init; }

        public string? DeviceNo { get; init; }

        public string? DeviceName { get; init; }

        public int? StatusCode { get; init; }

        public string? Status { get; init; }

        public string? AreaNo { get; init; }

        public string? LocationNo { get; init; }

        public int? RowCount { get; init; }

        public int? ColumnCount { get; init; }

        public int? InboundEnabled { get; init; }

        public int? OutboundEnabled { get; init; }

        public int? MaxTaskCount { get; init; }

        public int? TunnelType { get; init; }

        public int? ExecStatus { get; init; }

        public int? ModeType { get; init; }

        public string? Remark { get; init; }

        public DateTime? UpdateTime { get; init; }
    }
}
