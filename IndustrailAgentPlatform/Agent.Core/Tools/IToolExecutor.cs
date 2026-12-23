using Agent.Core.Llm;

namespace Agent.Core.Tools;

/// <summary>
/// 工具执行器：负责已注册工具的查找、执行，以及把统一结果转换为回传大模型的 JSON。
/// </summary>
public interface IToolExecutor
{
    /// <summary>提供给大模型的工具定义列表（未注册任何工具时返回空列表）。</summary>
    IReadOnlyList<ToolDefinition> GetDefinitions();

    /// <summary>
    /// 按名称执行工具，并将 <see cref="ToolResult"/> 转换为回传给模型的 JSON 文本：
    /// 成功时为 {"success":true,"data":{...}}，失败时为 {"success":false,"error_code":"...","error_message":"..."}。
    /// 工具未知、未返回结果或执行异常时同样返回统一的失败结构，不向调用方抛出异常（取消除外）。
    /// </summary>
    Task<string> ExecuteAsync(string toolName, string argumentsJson, CancellationToken cancellationToken = default);
}
