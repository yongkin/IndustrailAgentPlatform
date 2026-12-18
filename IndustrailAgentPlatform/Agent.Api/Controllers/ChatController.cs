using System.ComponentModel.DataAnnotations;
using Agent.Core.Conversations;
using Agent.Core.Llm;
using Microsoft.AspNetCore.Mvc;

namespace Agent.Api.Controllers;

/// <summary>
/// 多轮对话接口：按“用户 + 会话”隔离历史，调用大模型时自动携带上下文。
/// 用户身份通过请求头 X-User-Id 传递，不同用户之间会话完全隔离。
/// </summary>
[ApiController]
[Route("api/chat")]
public sealed class ChatController : ControllerBase
{
    private const string UserIdHeaderName = "X-User-Id";

    private readonly IConversationManager _conversationManager;

    /// <summary>初始化控制器。</summary>
    public ChatController(IConversationManager conversationManager)
    {
        _conversationManager = conversationManager;
    }

    /// <summary>
    /// 发送一条用户消息。首次对话可不传 sessionId（服务端生成并在响应中返回），
    /// 后续消息原样带回同一 sessionId 即可让模型看到之前的上下文。
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<ChatResponse>> PostAsync(
        [FromBody] ChatRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return MissingUserProblem();
        }

        var sessionId = string.IsNullOrWhiteSpace(request.SessionId)
            ? Guid.NewGuid().ToString("N")
            : request.SessionId.Trim();

        try
        {
            var reply = await _conversationManager.SendMessageAsync(userId, sessionId, request.Message, cancellationToken);
            return Ok(new ChatResponse(
                sessionId,
                reply.Content,
                reply.Model,
                reply.FinishReason,
                reply.Usage.InputTokens,
                reply.Usage.OutputTokens,
                reply.Usage.IsEstimated,
                (long)reply.Duration.TotalMilliseconds));
        }
        catch (LlmException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "大模型调用失败",
                detail: ex.Message);
        }
    }

    /// <summary>查看指定会话的历史消息。</summary>
    [HttpGet("{sessionId}/history")]
    public async Task<ActionResult<IReadOnlyList<ConversationMessage>>> GetHistoryAsync(
        string sessionId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return MissingUserProblem();
        }

        var history = await _conversationManager.GetHistoryAsync(userId, sessionId, cancellationToken);
        return Ok(history);
    }

    /// <summary>清除指定会话的全部历史。</summary>
    [HttpDelete("{sessionId}")]
    public IActionResult Delete(string sessionId)
    {
        if (!TryGetUserId(out var userId))
        {
            return MissingUserProblem();
        }

        return _conversationManager.RemoveSession(userId, sessionId) ? NoContent() : NotFound();
    }

    private bool TryGetUserId(out string userId)
    {
        userId = Request.Headers[UserIdHeaderName].ToString().Trim();
        return !string.IsNullOrEmpty(userId);
    }

    private ObjectResult MissingUserProblem() => Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "缺少用户标识",
        detail: $"请在请求头 {UserIdHeaderName} 中提供用户标识，用于隔离不同用户的会话。");
}

/// <summary>对话请求。</summary>
public sealed record ChatRequest
{
    /// <summary>会话标识。首次对话可不传，响应中会返回；要继续同一会话需原样带回。</summary>
    public string? SessionId { get; init; }

    /// <summary>用户消息内容。</summary>
    [Required(ErrorMessage = "message 不能为空。")]
    public string Message { get; init; } = string.Empty;
}

/// <summary>对话响应，包含会话标识与 Token 统计。</summary>
/// <param name="SessionId">会话标识，后续对话需带回。</param>
/// <param name="Content">模型回复内容。</param>
/// <param name="Model">模型名称。</param>
/// <param name="FinishReason">结束原因。</param>
/// <param name="InputTokens">输入 Token 数（仅本轮）。</param>
/// <param name="OutputTokens">输出 Token 数（仅本轮）。</param>
/// <param name="UsageEstimated">Token 是否为本地估算值。</param>
/// <param name="DurationMs">请求耗时（毫秒）。</param>
public sealed record ChatResponse(
    string SessionId,
    string Content,
    string Model,
    string? FinishReason,
    int InputTokens,
    int OutputTokens,
    bool UsageEstimated,
    long DurationMs);
