using System.Net;

namespace Agent.Core.Llm;

/// <summary>
/// 大模型调用异常基类。
/// </summary>
public class LlmException : Exception
{
    /// <summary>初始化异常。</summary>
    /// <param name="message">错误描述。</param>
    /// <param name="innerException">内部异常。</param>
    /// <param name="isRetryable">是否属于瞬时故障，可通过重试恢复。</param>
    public LlmException(string message, Exception? innerException = null, bool isRetryable = false)
        : base(message, innerException)
    {
        IsRetryable = isRetryable;
    }

    /// <summary>是否属于瞬时故障，可通过重试恢复。</summary>
    public bool IsRetryable { get; }
}

/// <summary>
/// 大模型接口返回了非成功的 HTTP 状态码。
/// </summary>
public sealed class LlmApiException : LlmException
{
    /// <summary>初始化异常。</summary>
    /// <param name="statusCode">HTTP 状态码。</param>
    /// <param name="errorCode">接口返回的错误码（error.code），可能为空。</param>
    /// <param name="message">错误描述。</param>
    /// <param name="responseBody">接口返回的原始响应体，便于排查问题。</param>
    public LlmApiException(HttpStatusCode statusCode, string? errorCode, string message, string? responseBody)
        : base(message, innerException: null, IsRetryableStatus(statusCode))
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
        ResponseBody = responseBody;
    }

    /// <summary>HTTP 状态码。</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>接口返回的错误码（error.code），可能为空。</summary>
    public string? ErrorCode { get; }

    /// <summary>接口返回的原始响应体，便于排查问题。</summary>
    public string? ResponseBody { get; }

    private static bool IsRetryableStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
        || (int)statusCode >= 500;
}

/// <summary>
/// 大模型接口返回的内容不符合预期格式。
/// </summary>
public sealed class LlmResponseException : LlmException
{
    /// <summary>初始化异常。</summary>
    /// <param name="message">错误描述。</param>
    /// <param name="innerException">内部异常。</param>
    public LlmResponseException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
