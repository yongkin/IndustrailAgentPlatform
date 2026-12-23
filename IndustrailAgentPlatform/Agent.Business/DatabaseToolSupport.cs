using System.Text.Json;
using MySqlConnector;

namespace Agent.Business;

/// <summary>
/// WCS 数据库工具共用的参数解析、连接与读取辅助方法。
/// </summary>
internal static class DatabaseToolSupport
{
    /// <summary>
    /// 解析模型生成的参数 JSON。字符串与数字统一转为去空白后的字符串，
    /// 空字符串与 null 视为未提供；非对象或非法值抛出 <see cref="ArgumentException"/>。
    /// </summary>
    internal static Dictionary<string, string> ParseArguments(string argumentsJson)
    {
        var arguments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return arguments;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(argumentsJson);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"工具参数不是合法 JSON：{ex.Message}", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("工具参数必须是 JSON 对象。");
            }

            foreach (var property in root.EnumerateObject())
            {
                var value = property.Value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number => property.Value.GetRawText(),
                    _ => throw new ArgumentException($"{property.Name} 参数必须是字符串或数字。"),
                };

                if (!string.IsNullOrWhiteSpace(value))
                {
                    arguments[property.Name] = value.Trim();
                }
            }
        }

        return arguments;
    }

    /// <summary>取可选参数，未提供或为空时返回 null。</summary>
    internal static string? GetOptionalArgument(Dictionary<string, string> arguments, string name) =>
        arguments.TryGetValue(name, out var value) ? value : null;

    /// <summary>取必填参数，缺失时抛出 <see cref="ArgumentException"/>。</summary>
    internal static string GetRequiredArgument(Dictionary<string, string> arguments, string name) =>
        arguments.TryGetValue(name, out var value)
            ? value
            : throw new ArgumentException($"缺少必填参数：{name}。");

    /// <summary>表名来自配置文件，仍校验字符集合并加反引号，防止配置错误导致 SQL 异常。</summary>
    internal static string QuoteIdentifier(string identifier, string configKey)
    {
        if (string.IsNullOrWhiteSpace(identifier) || !identifier.All(c => char.IsLetterOrDigit(c) || c == '_'))
        {
            throw new InvalidOperationException($"Database:{configKey} 只能是字母、数字和下划线组成的表名。");
        }

        return $"`{identifier}`";
    }

    /// <summary>创建并打开 MySQL 连接；打开失败时释放连接后再抛出异常。</summary>
    internal static async Task<MySqlConnection> OpenConnectionAsync(DatabaseOptions options, CancellationToken cancellationToken)
    {
        var connection = new MySqlConnection(options.BuildConnectionString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static string? GetNullableString(MySqlDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    internal static int? GetNullableInt32(MySqlDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }

    internal static DateTime? GetNullableDateTime(MySqlDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetDateTime(ordinal);
    }

    /// <summary>把 datetime 列格式化为 "yyyy-MM-dd HH:mm:ss" 文本，便于与 varchar 时间列保持一致的输出结构。</summary>
    internal static string? GetNullableDateTimeText(MySqlDataReader reader, string column) =>
        GetNullableDateTime(reader, column)?.ToString("yyyy-MM-dd HH:mm:ss");

    /// <summary>空字符串统一转换为 null。</summary>
    internal static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
