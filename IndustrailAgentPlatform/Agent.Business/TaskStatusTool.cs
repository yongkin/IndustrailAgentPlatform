using System.Globalization;
using System.Text;
using Agent.Core.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Agent.Business;

/// <summary>
/// 查询任务状态工具：从 MySQL 的当前任务表（wcstask）与历史任务表（bakwcstask）读取任务执行状态。
/// 模型通过 taskId 参数匹配任务号（TASKNO）或任务记录 ID，留空时返回最新任务。
/// 查询失败不抛出异常，而是返回失败的 <see cref="ToolResult"/>，由模型决定后续处理。
/// </summary>
public sealed class TaskStatusTool : IAgentTool
{
    /// <summary>工具名称，模型在 tool_calls 中通过该名称调用。</summary>
    public const string ToolName = "GetTaskStatus";

    private readonly DatabaseOptions _options;
    private readonly string _quotedTaskTypeTable;
    private readonly ILogger<TaskStatusTool> _logger;

    /// <summary>初始化工具。</summary>
    public TaskStatusTool(IOptions<DatabaseOptions> options, ILogger<TaskStatusTool> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options.Value;
        _quotedTaskTypeTable = DatabaseToolSupport.QuoteIdentifier(_options.TaskTypeTable, nameof(_options.TaskTypeTable));
    }

    /// <inheritdoc />
    public string Name => ToolName;

    /// <inheritdoc />
    public string Description =>
        "查询 WCS 任务的执行状态（同时查询当前任务表与历史任务表），返回任务号、任务类型及名称、出入库标识、" +
        "执行状态码、完成标记、源/目标货位、物料、托盘、错误信息、任务步骤及时间。" +
        "参数 taskId 填写任务号（如 19331）或任务记录 ID；不确定时留空以查询最新任务。" +
        "当需要确认任务是否执行、执行进度或失败原因时，调用此工具。";

    /// <inheritdoc />
    public string ParametersJson => """
        {
          "type": "object",
          "properties": {
            "taskId": {
              "type": "string",
              "description": "任务号（TASKNO，例如 19331）或任务记录 ID，必须是数字；不确定时留空，返回最新的任务记录"
            }
          },
          "required": []
        }
        """;

    /// <inheritdoc />
    public async Task<ToolResult> ExecuteAsync(string argumentsJson, CancellationToken cancellationToken = default)
    {
        long? taskId = null;
        try
        {
            var arguments = DatabaseToolSupport.ParseArguments(argumentsJson);
            var taskIdText = DatabaseToolSupport.GetOptionalArgument(arguments, "taskId");
            if (taskIdText is not null)
            {
                if (!long.TryParse(taskIdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    throw new ArgumentException($"taskId 必须是数字形式的任务号或任务记录 ID：{taskIdText}。");
                }
                taskId = parsed;
            }
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning("任务状态工具参数无效：{Message}", ex.Message);
            return ToolResult.Fail(ToolErrorCodes.InvalidArgument, ex.Message);
        }

        try
        {
            var tasks = await QueryAsync(taskId, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("任务状态查询完成：taskId={TaskId}，返回 {Count} 条", taskId, tasks.Count);
            return ToolResult.Ok(new TaskStatusQueryResult
            {
                Found = tasks.Count > 0,
                Count = tasks.Count,
                Tasks = tasks,
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 数据库不可用等异常不中断流程：把错误信息回传给模型，由模型继续处理。
            _logger.LogError(ex, "任务状态查询失败：taskId={TaskId}", taskId);
            return ToolResult.Fail(ToolErrorCodes.DatabaseError, $"查询任务状态失败：{ex.Message}");
        }
    }

    private async Task<List<TaskStatus>> QueryAsync(long? taskId, CancellationToken cancellationToken)
    {
        var tasks = new List<TaskStatus>();
        tasks.AddRange(await QueryTableAsync(_options.TaskTable, nameof(_options.TaskTable), taskId, stringTimeColumns: false, cancellationToken).ConfigureAwait(false));
        tasks.AddRange(await QueryTableAsync(_options.TaskHistoryTable, nameof(_options.TaskHistoryTable), taskId, stringTimeColumns: true, cancellationToken).ConfigureAwait(false));

        return tasks
            .OrderByDescending(task => task.CreateTime, StringComparer.Ordinal)
            .ThenByDescending(task => task.Id)
            .Take(_options.QueryLimit)
            .ToList();
    }

    private async Task<List<TaskStatus>> QueryTableAsync(
        string tableName,
        string configKey,
        long? taskId,
        bool stringTimeColumns,
        CancellationToken cancellationToken)
    {
        // 表名来自配置，统一校验并加反引号；参数值一律走参数化查询。
        var quotedTable = DatabaseToolSupport.QuoteIdentifier(tableName, configKey);
        var sql = new StringBuilder();
        sql.Append("SELECT t.`ID`, t.`TASKNO`, t.`TASKTYPE`, ot.`TYPENAME`, ot.`IOPROP`, t.`IOTYPE`, t.`TRANSFERNO`, t.`CURRLOCNO`, ");
        sql.Append("t.`SLOCNO`, t.`DLOCNO`, t.`PALLETNO`, t.`MATERCODE`, t.`EXECSTATUS`, t.`FINISHFLAG`, t.`FINISHSTATUS`, ");
        sql.Append("t.`ERRCODE`, t.`ERRDESC`, t.`TASKSTEP`, t.`EXECBTIME`, t.`EXECETIME`, t.`CREATE_TIME`, t.`UPDATE_TIME` ");
        sql.Append($"FROM {quotedTable} t ");
        sql.Append($"LEFT JOIN {_quotedTaskTypeTable} ot ON ot.`TYPENO` = t.`TASKTYPE` ");
        if (taskId is not null)
        {
            sql.Append("WHERE t.`TASKNO` = @taskId OR t.`ID` = @taskId ");
        }
        sql.Append("ORDER BY t.`CREATE_TIME` DESC, t.`ID` DESC LIMIT @limit");

        await using var connection = await DatabaseToolSupport.OpenConnectionAsync(_options, cancellationToken).ConfigureAwait(false);
        await using var command = new MySqlCommand(sql.ToString(), connection);
        if (taskId is not null)
        {
            command.Parameters.AddWithValue("@taskId", taskId.Value);
        }
        command.Parameters.AddWithValue("@limit", _options.QueryLimit);

        var tasks = new List<TaskStatus>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tasks.Add(new TaskStatus
            {
                DataSource = tableName,
                Id = DatabaseToolSupport.GetNullableInt32(reader, "ID"),
                TaskNo = DatabaseToolSupport.GetNullableInt32(reader, "TASKNO"),
                TaskType = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "TASKTYPE")),
                TaskTypeName = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "TYPENAME")),
                IoType = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "IOPROP"))
                    ?? DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "IOTYPE")),
                TransferNo = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "TRANSFERNO")),
                CurrentLocationNo = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "CURRLOCNO")),
                SourceLocationNo = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "SLOCNO")),
                TargetLocationNo = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "DLOCNO")),
                PalletNo = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "PALLETNO")),
                MaterialCode = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "MATERCODE")),
                ExecStatus = DatabaseToolSupport.GetNullableInt32(reader, "EXECSTATUS"),
                FinishFlag = DatabaseToolSupport.GetNullableInt32(reader, "FINISHFLAG"),
                FinishStatus = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "FINISHSTATUS")),
                ErrorCode = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "ERRCODE")),
                ErrorDescription = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "ERRDESC")),
                TaskStep = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "TASKSTEP")),
                // 当前任务表 EXECBTIME/EXECETIME 为 datetime，历史任务表为 varchar，分别按对应类型读取并统一为文本。
                ExecBeginTime = ReadTime(reader, "EXECBTIME", stringTimeColumns),
                ExecEndTime = ReadTime(reader, "EXECETIME", stringTimeColumns),
                CreateTime = DatabaseToolSupport.GetNullableDateTimeText(reader, "CREATE_TIME"),
                UpdateTime = DatabaseToolSupport.GetNullableDateTimeText(reader, "UPDATE_TIME"),
            });
        }

        return tasks;
    }

    private static string? ReadTime(MySqlDataReader reader, string column, bool asString) =>
        asString
            ? DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, column))
            : DatabaseToolSupport.GetNullableDateTimeText(reader, column);

    /// <summary>工具结果外层结构。</summary>
    private sealed record TaskStatusQueryResult
    {
        public bool Found { get; init; }

        public int Count { get; init; }

        public IReadOnlyList<TaskStatus> Tasks { get; init; } = [];
    }

    /// <summary>单条任务状态（字段来自 wcstask 或 bakwcstask 表）。</summary>
    private sealed record TaskStatus
    {
        public string DataSource { get; init; } = "";

        public int? Id { get; init; }

        public int? TaskNo { get; init; }

        public string? TaskType { get; init; }

        public string? TaskTypeName { get; init; }

        public string? IoType { get; init; }

        public string? TransferNo { get; init; }

        public string? CurrentLocationNo { get; init; }

        public string? SourceLocationNo { get; init; }

        public string? TargetLocationNo { get; init; }

        public string? PalletNo { get; init; }

        public string? MaterialCode { get; init; }

        public int? ExecStatus { get; init; }

        public int? FinishFlag { get; init; }

        public string? FinishStatus { get; init; }

        public string? ErrorCode { get; init; }

        public string? ErrorDescription { get; init; }

        public string? TaskStep { get; init; }

        public string? ExecBeginTime { get; init; }

        public string? ExecEndTime { get; init; }

        public string? CreateTime { get; init; }

        public string? UpdateTime { get; init; }
    }
}
