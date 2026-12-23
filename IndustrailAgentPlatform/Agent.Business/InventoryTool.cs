using System.Text;
using Agent.Core.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Agent.Business;

/// <summary>
/// 查询库存工具：从 MySQL 的货位库存表（wcsstockloc）读取货位上的物料、托盘与数量信息。
/// 模型通过 locationCode 参数匹配货位号（LocNo，支持部分匹配），留空时返回全部库存（受 QueryLimit 限制）。
/// 查询失败不抛出异常，而是返回失败的 <see cref="ToolResult"/>，由模型决定后续处理。
/// </summary>
public sealed class InventoryTool : IAgentTool
{
    /// <summary>工具名称，模型在 tool_calls 中通过该名称调用。</summary>
    public const string ToolName = "GetInventory";

    private readonly DatabaseOptions _options;
    private readonly string _quotedTable;
    private readonly ILogger<InventoryTool> _logger;

    /// <summary>初始化工具。</summary>
    public InventoryTool(IOptions<DatabaseOptions> options, ILogger<InventoryTool> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options.Value;
        _quotedTable = DatabaseToolSupport.QuoteIdentifier(_options.InventoryTable, nameof(_options.InventoryTable));
    }

    /// <inheritdoc />
    public string Name => ToolName;

    /// <inheritdoc />
    public string Description =>
        "查询 WCS 数据库中的货位库存，返回货位号、物料编码与名称、批次、托盘号、整托数量、当前数量、" +
        "满托标记、货位类型及更新时间等信息。参数 locationCode 填写货位号（如 01010101），支持部分匹配；" +
        "不确定时留空返回全部库存。当需要确认某货位的库存或物料存放位置时，调用此工具。";

    /// <inheritdoc />
    public string ParametersJson => """
        {
          "type": "object",
          "properties": {
            "locationCode": {
              "type": "string",
              "description": "货位号（例如 01010101），支持部分匹配；不确定时留空，返回全部库存"
            }
          },
          "required": []
        }
        """;

    /// <inheritdoc />
    public async Task<ToolResult> ExecuteAsync(string argumentsJson, CancellationToken cancellationToken = default)
    {
        string? locationCode;
        try
        {
            var arguments = DatabaseToolSupport.ParseArguments(argumentsJson);
            locationCode = DatabaseToolSupport.GetOptionalArgument(arguments, "locationCode");
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning("库存查询工具参数无效：{Message}", ex.Message);
            return ToolResult.Fail(ToolErrorCodes.InvalidArgument, ex.Message);
        }

        try
        {
            var inventory = await QueryAsync(locationCode, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("库存查询完成：locationCode={LocationCode}，返回 {Count} 条", locationCode, inventory.Count);
            return ToolResult.Ok(new InventoryQueryResult
            {
                Found = inventory.Count > 0,
                Count = inventory.Count,
                Inventory = inventory,
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 数据库不可用等异常不中断流程：把错误信息回传给模型，由模型继续处理。
            _logger.LogError(ex, "库存查询失败：locationCode={LocationCode}", locationCode);
            return ToolResult.Fail(ToolErrorCodes.DatabaseError, $"查询库存失败：{ex.Message}");
        }
    }

    private async Task<List<InventoryItem>> QueryAsync(string? locationCode, CancellationToken cancellationToken)
    {
        var sql = new StringBuilder();
        sql.Append("SELECT `Id`, `LocNo`, `MaterCode`, `MATERNAME`, `PalletNo`, `Batno`, `LocKind`, `FullPalletQty`, ");
        sql.Append("`PalletQty`, `FullPalletFlag`, `LocMaterType`, `LocType`, `MaterProductDate`, `ValidDate`, ");
        sql.Append("`OrderLineID`, `Grade`, `OERE`, `create_time`, `update_time`, `use_flag` ");
        sql.Append($"FROM {_quotedTable} ");
        if (locationCode is not null)
        {
            // 参数值一律走参数化查询，仅表名来自配置（已校验并加反引号）。
            sql.Append("WHERE `LocNo` LIKE @keyword ");
        }
        sql.Append("ORDER BY `LocNo` LIMIT @limit");

        await using var connection = await DatabaseToolSupport.OpenConnectionAsync(_options, cancellationToken).ConfigureAwait(false);
        await using var command = new MySqlCommand(sql.ToString(), connection);
        if (locationCode is not null)
        {
            command.Parameters.AddWithValue("@keyword", $"%{locationCode}%");
        }
        command.Parameters.AddWithValue("@limit", _options.QueryLimit);

        var items = new List<InventoryItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new InventoryItem
            {
                Id = DatabaseToolSupport.GetNullableInt32(reader, "Id"),
                LocationCode = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "LocNo")),
                MaterialCode = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "MaterCode")),
                MaterialName = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "MATERNAME")),
                PalletNo = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "PalletNo")),
                BatchNo = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "Batno")),
                LocationKind = DatabaseToolSupport.GetNullableInt32(reader, "LocKind"),
                FullPalletQty = DatabaseToolSupport.GetNullableInt32(reader, "FullPalletQty"),
                PalletQty = DatabaseToolSupport.GetNullableInt32(reader, "PalletQty"),
                FullPalletFlag = DatabaseToolSupport.GetNullableInt32(reader, "FullPalletFlag"),
                LocationMaterialType = DatabaseToolSupport.GetNullableInt32(reader, "LocMaterType"),
                LocationType = DatabaseToolSupport.GetNullableInt32(reader, "LocType"),
                MaterialProductDate = DatabaseToolSupport.GetNullableDateTimeText(reader, "MaterProductDate"),
                ValidDate = DatabaseToolSupport.GetNullableDateTimeText(reader, "ValidDate"),
                OrderLineId = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "OrderLineID")),
                Grade = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "Grade")),
                Oere = DatabaseToolSupport.EmptyToNull(DatabaseToolSupport.GetNullableString(reader, "OERE")),
                UseFlag = DatabaseToolSupport.GetNullableInt32(reader, "use_flag"),
                CreateTime = DatabaseToolSupport.GetNullableDateTimeText(reader, "create_time"),
                UpdateTime = DatabaseToolSupport.GetNullableDateTimeText(reader, "update_time"),
            });
        }

        return items;
    }

    /// <summary>工具结果外层结构。</summary>
    private sealed record InventoryQueryResult
    {
        public bool Found { get; init; }

        public int Count { get; init; }

        public IReadOnlyList<InventoryItem> Inventory { get; init; } = [];
    }

    /// <summary>单条货位库存（字段来自 wcsstockloc 表）。</summary>
    private sealed record InventoryItem
    {
        public int? Id { get; init; }

        public string? LocationCode { get; init; }

        public string? MaterialCode { get; init; }

        public string? MaterialName { get; init; }

        public string? PalletNo { get; init; }

        public string? BatchNo { get; init; }

        public int? LocationKind { get; init; }

        public int? FullPalletQty { get; init; }

        public int? PalletQty { get; init; }

        public int? FullPalletFlag { get; init; }

        public int? LocationMaterialType { get; init; }

        public int? LocationType { get; init; }

        public string? MaterialProductDate { get; init; }

        public string? ValidDate { get; init; }

        public string? OrderLineId { get; init; }

        public string? Grade { get; init; }

        public string? Oere { get; init; }

        public int? UseFlag { get; init; }

        public string? CreateTime { get; init; }

        public string? UpdateTime { get; init; }
    }
}
