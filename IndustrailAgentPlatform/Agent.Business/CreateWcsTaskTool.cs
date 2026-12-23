using Agent.Core.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Agent.Business;

/// <summary>
/// 创建 WCS 任务工具：向 MySQL 的当前任务表（wcstask）插入一条新任务记录。
/// taskType 支持任务类型编码或名称（来自 wcsordertype 表），source/target 分别写入 SLOCNO/DLOCNO，
/// TASKNO 取当前任务表与历史任务表的最大任务号加一，EXECSTATUS 置为 0（待执行）。
/// 参数错误或数据库异常不抛出，而是返回失败的 <see cref="ToolResult"/>，由模型决定后续处理。
/// </summary>
public sealed class CreateWcsTaskTool : IAgentTool
{
    /// <summary>工具名称，模型在 tool_calls 中通过该名称调用。</summary>
    public const string ToolName = "CreateWcsTask";

    /// <summary>SLOCNO/DLOCNO 字段长度上限（wcstask 表中为 varchar(20)）。</summary>
    private const int MaxLocationLength = 20;

    /// <summary>新建任务的初始任务步骤。</summary>
    private const string InitialTaskStep = "00";

    private readonly DatabaseOptions _options;
    private readonly string _quotedTaskTable;
    private readonly string _quotedTaskHistoryTable;
    private readonly string _quotedTaskTypeTable;
    private readonly ILogger<CreateWcsTaskTool> _logger;

    /// <summary>初始化工具。</summary>
    public CreateWcsTaskTool(IOptions<DatabaseOptions> options, ILogger<CreateWcsTaskTool> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options.Value;
        _quotedTaskTable = DatabaseToolSupport.QuoteIdentifier(_options.TaskTable, nameof(_options.TaskTable));
        _quotedTaskHistoryTable = DatabaseToolSupport.QuoteIdentifier(_options.TaskHistoryTable, nameof(_options.TaskHistoryTable));
        _quotedTaskTypeTable = DatabaseToolSupport.QuoteIdentifier(_options.TaskTypeTable, nameof(_options.TaskTypeTable));
    }

    /// <inheritdoc />
    public string Name => ToolName;

    /// <inheritdoc />
    public string Description =>
        "在 WCS 数据库中创建一条新的任务记录（写入当前任务表，初始执行状态为 0 待执行）。" +
        "taskType 填任务类型编码或名称（10065 生产入库、10068 生产出库、10067 出库移库、10040 剃毛分选、10041 入库分选）；" +
        "source 填源货位或站台编号（写入 SLOCNO）；target 填目标货位或站台编号（写入 DLOCNO）。" +
        "这是写操作，仅在用户明确要求创建 WCS 任务且参数齐全时调用，不得自行创建任务。";

    /// <inheritdoc />
    public string ParametersJson => """
        {
          "type": "object",
          "properties": {
            "taskType": {
              "type": "string",
              "description": "任务类型编码或名称：10065 生产入库、10068 生产出库、10067 出库移库、10040 剃毛分选、10041 入库分选"
            },
            "source": {
              "type": "string",
              "description": "源货位或站台编号（写入 SLOCNO），例如 01020901，最长 20 个字符"
            },
            "target": {
              "type": "string",
              "description": "目标货位或站台编号（写入 DLOCNO），例如 7002108，最长 20 个字符"
            }
          },
          "required": ["taskType", "source", "target"]
        }
        """;

    /// <inheritdoc />
    public async Task<ToolResult> ExecuteAsync(string argumentsJson, CancellationToken cancellationToken = default)
    {
        string taskType;
        string source;
        string target;
        try
        {
            var arguments = DatabaseToolSupport.ParseArguments(argumentsJson);
            taskType = DatabaseToolSupport.GetRequiredArgument(arguments, "taskType");
            source = DatabaseToolSupport.GetRequiredArgument(arguments, "source");
            target = DatabaseToolSupport.GetRequiredArgument(arguments, "target");
            if (source.Length > MaxLocationLength)
            {
                throw new ArgumentException($"source 长度不能超过 {MaxLocationLength} 个字符。");
            }
            if (target.Length > MaxLocationLength)
            {
                throw new ArgumentException($"target 长度不能超过 {MaxLocationLength} 个字符。");
            }
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning("创建 WCS 任务工具参数无效：{Message}", ex.Message);
            return ToolResult.Fail(ToolErrorCodes.InvalidArgument, ex.Message);
        }

        try
        {
            return await CreateAsync(taskType, source, target, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ArgumentException ex)
        {
            // 任务类型未在字典表中找到等业务参数错误，直接返回原因给模型。
            _logger.LogWarning("创建 WCS 任务参数无效：{Message}", ex.Message);
            return ToolResult.Fail(ToolErrorCodes.InvalidArgument, ex.Message);
        }
        catch (Exception ex)
        {
            // 数据库不可用等异常不中断流程：把错误信息回传给模型，由模型继续处理。
            _logger.LogError(ex, "创建 WCS 任务失败：taskType={TaskType}，source={Source}，target={Target}", taskType, source, target);
            return ToolResult.Fail(ToolErrorCodes.DatabaseError, $"创建 WCS 任务失败：{ex.Message}");
        }
    }

    private async Task<ToolResult> CreateAsync(string taskType, string source, string target, CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseToolSupport.OpenConnectionAsync(_options, cancellationToken).ConfigureAwait(false);

        var taskTypes = await QueryTaskTypesAsync(connection, cancellationToken).ConfigureAwait(false);
        var matched = taskTypes.FirstOrDefault(option =>
            string.Equals(option.TypeNo, taskType, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(option.TypeName, taskType, StringComparison.OrdinalIgnoreCase));
        if (matched is null)
        {
            var available = string.Join("、", taskTypes.Select(option => $"{option.TypeNo} {option.TypeName}"));
            throw new ArgumentException($"任务类型非法：{taskType}。可选值：{available}。");
        }

        var now = DateTime.Now;
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var taskNo = await GetNextTaskNoAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var insertSql =
            $"INSERT INTO {_quotedTaskTable} " +
            "(`TASKNO`, `TASKTYPE`, `SLOCNO`, `DLOCNO`, `IOTYPE`, `EXECSTATUS`, `FINISHFLAG`, `TASKSTEP`, `CREATE_TIME`, `UPDATE_TIME`, `USE_FLAG`) " +
            "VALUES (@taskNo, @taskType, @source, @target, @ioType, 0, 0, @taskStep, @now, @now, 1)";
        await using var insertCommand = new MySqlCommand(insertSql, connection, transaction);
        insertCommand.Parameters.AddWithValue("@taskNo", taskNo);
        insertCommand.Parameters.AddWithValue("@taskType", matched.TypeNo);
        insertCommand.Parameters.AddWithValue("@source", source);
        insertCommand.Parameters.AddWithValue("@target", target);
        insertCommand.Parameters.AddWithValue("@ioType", (object?)matched.IoProp ?? DBNull.Value);
        insertCommand.Parameters.AddWithValue("@taskStep", InitialTaskStep);
        insertCommand.Parameters.AddWithValue("@now", now);
        await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        var id = insertCommand.LastInsertedId;
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "WCS 任务创建成功：id={Id}，taskNo={TaskNo}，taskType={TaskType}，source={Source}，target={Target}",
            id, taskNo, matched.TypeNo, source, target);

        return ToolResult.Ok(new CreateWcsTaskResult
        {
            Success = true,
            Id = id,
            TaskNo = taskNo,
            TaskType = matched.TypeNo,
            TaskTypeName = matched.TypeName,
            IoType = matched.IoProp,
            Source = source,
            Target = target,
            ExecStatus = 0,
        });
    }

    /// <summary>读取任务类型字典（wcsordertype），用于校验 taskType 并取得标准编码与出入库标识。</summary>
    private async Task<List<TaskTypeOption>> QueryTaskTypesAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        var sql =
            $"SELECT CAST(`TYPENO` AS CHAR) AS `TYPENO`, `TYPENAME`, `IOPROP` FROM {_quotedTaskTypeTable} " +
            "WHERE (`USE_FLAG` IS NULL OR `USE_FLAG` = 1) ORDER BY `TYPENO`";
        await using var command = new MySqlCommand(sql, connection);
        var options = new List<TaskTypeOption>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            options.Add(new TaskTypeOption(
                DatabaseToolSupport.GetNullableString(reader, "TYPENO") ?? string.Empty,
                DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "TYPENAME")),
                DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "IOPROP"))));
        }

        return options;
    }

    /// <summary>取当前任务表与历史任务表的最大任务号加一，作为新任务的 TASKNO。</summary>
    private async Task<int> GetNextTaskNoAsync(MySqlConnection connection, MySqlTransaction transaction, CancellationToken cancellationToken)
    {
        var sql =
            $"SELECT GREATEST(COALESCE((SELECT MAX(`TASKNO`) FROM {_quotedTaskTable}), 0), " +
            $"COALESCE((SELECT MAX(`TASKNO`) FROM {_quotedTaskHistoryTable}), 0)) + 1";
        await using var command = new MySqlCommand(sql, connection, transaction);
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result);
    }

    /// <summary>任务类型字典项。</summary>
    private sealed record TaskTypeOption(string TypeNo, string? TypeName, string? IoProp);

    /// <summary>创建任务结果。</summary>
    private sealed record CreateWcsTaskResult
    {
        public bool Success { get; init; }

        public long Id { get; init; }

        public int TaskNo { get; init; }

        public string TaskType { get; init; } = string.Empty;

        public string? TaskTypeName { get; init; }

        public string? IoType { get; init; }

        public string Source { get; init; } = string.Empty;

        public string Target { get; init; } = string.Empty;

        public int ExecStatus { get; init; }
    }
}
