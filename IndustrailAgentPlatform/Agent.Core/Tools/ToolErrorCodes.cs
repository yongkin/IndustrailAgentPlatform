namespace Agent.Core.Tools;

/// <summary>
/// 工具统一错误码。
/// </summary>
public static class ToolErrorCodes
{
    /// <summary>工具参数非法或缺少必填参数。</summary>
    public const string InvalidArgument = "INVALID_ARGUMENT";

    /// <summary>数据库访问或查询执行失败。</summary>
    public const string DatabaseError = "DATABASE_ERROR";

    /// <summary>模型请求的工具未注册。</summary>
    public const string ToolNotFound = "TOOL_NOT_FOUND";

    /// <summary>工具执行异常或未返回结果。</summary>
    public const string ToolExecutionError = "TOOL_EXECUTION_ERROR";
}
