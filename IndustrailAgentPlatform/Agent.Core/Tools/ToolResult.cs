using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Agent.Core.Tools;

/// <summary>
/// 工具统一返回结果：所有工具通过 <see cref="Ok"/> 或 <see cref="Fail"/> 返回，
/// 成功时 <see cref="Data"/> 为业务数据的 JSON 文本，失败时携带错误码与错误信息。
/// </summary>
public class ToolResult
{
    /// <summary>工具业务数据序列化选项：snake_case 字段名、忽略 null 字段、保留中文原文。</summary>
    private static readonly JsonSerializerOptions DataSerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>工具是否执行成功。</summary>
    public bool Success { get; set; }

    /// <summary>成功时的业务数据（JSON 文本）；失败时为空。</summary>
    public string? Data { get; set; }

    /// <summary>失败时的错误码；成功时为空。</summary>
    public string? ErrorCode { get; set; }

    /// <summary>失败时的错误信息；成功时为空。</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>构造成功结果，业务数据序列化为 JSON 文本。</summary>
    public static ToolResult Ok(object data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new ToolResult
        {
            Success = true,
            Data = JsonSerializer.Serialize(data, data.GetType(), DataSerializerOptions),
        };
    }

    /// <summary>构造失败结果，携带错误码与错误信息。</summary>
    public static ToolResult Fail(string errorCode, string message)
    {
        return new ToolResult
        {
            Success = false,
            ErrorCode = errorCode,
            ErrorMessage = message,
        };
    }
}
