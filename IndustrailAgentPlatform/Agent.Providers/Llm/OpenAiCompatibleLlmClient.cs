using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Agent.Core.Llm;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agent.Providers.Llm;

/// <summary>
/// 基于 OpenAI 兼容 Chat Completions 协议的大模型客户端，
/// 可对接 OpenAI、DeepSeek、vLLM、Ollama 等兼容服务。
/// </summary>
public sealed class OpenAiCompatibleLlmClient : ILLMClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly LlmClientOptions _options;
    private readonly ILogger<OpenAiCompatibleLlmClient> _logger;
    private int _totalInputTokens;
    private int _totalOutputTokens;

    /// <summary>初始化客户端。</summary>
    public OpenAiCompatibleLlmClient(
        HttpClient httpClient,
        IOptions<LlmClientOptions> options,
        ILogger<OpenAiCompatibleLlmClient> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        Model = _options.Model;
        SystemPrompt = _options.SystemPrompt;
    }

    /// <inheritdoc />
    public string? Model { get; set; }

    /// <inheritdoc />
    public string? SystemPrompt { get; set; }

    /// <inheritdoc />
    public IReadOnlyList<ToolDefinition>? Tools { get; set; }

    /// <inheritdoc />
    public TokenUsage TotalUsage => new(Volatile.Read(ref _totalInputTokens), Volatile.Read(ref _totalOutputTokens));

    /// <inheritdoc />
    public Task<ChatReply> SendAsync(string userMessage, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userMessage);
        return SendAsync([ChatMessage.User(userMessage)], cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ChatReply> SendAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0)
        {
            throw new ArgumentException("消息列表不能为空。", nameof(messages));
        }

        var request = BuildRequest(messages);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await SendOnceAsync(request, messages, cancellationToken).ConfigureAwait(false);
            }
            catch (LlmException ex) when (ex.IsRetryable && attempt < _options.MaxRetries)
            {
                var delay = GetRetryDelay(attempt);
                _logger.LogWarning(
                    ex,
                    "大模型调用失败（第 {Attempt}/{MaxRetries} 次重试），{DelayMs}ms 后重试",
                    attempt + 1,
                    _options.MaxRetries,
                    (long)delay.TotalMilliseconds);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<ChatReply> SendOnceAsync(
        ChatCompletionRequest request,
        IReadOnlyList<ChatMessage> messages,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint())
        {
            Content = JsonContent.Create(request, options: SerializerOptions),
        };
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(_options.Timeout);

        try
        {
            using var response = await _httpClient
                .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token)
                .ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(timeoutSource.Token).ConfigureAwait(false);
            stopwatch.Stop();

            if (!response.IsSuccessStatusCode)
            {
                throw BuildApiException(response.StatusCode, body);
            }

            var reply = ParseReply(body, messages, stopwatch.Elapsed);
            Interlocked.Add(ref _totalInputTokens, reply.Usage.InputTokens);
            Interlocked.Add(ref _totalOutputTokens, reply.Usage.OutputTokens);
            _logger.LogInformation(
                "大模型调用成功：model={Model}，输入 {InputTokens} tokens，输出 {OutputTokens} tokens，耗时 {ElapsedMs}ms",
                reply.Model,
                reply.Usage.InputTokens,
                reply.Usage.OutputTokens,
                stopwatch.ElapsedMilliseconds);
            return reply;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmException($"调用大模型超时（超过 {_options.Timeout.TotalSeconds:0} 秒）。", isRetryable: true);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException($"无法连接大模型服务：{ex.Message}", ex, isRetryable: true);
        }
    }

    private ChatCompletionRequest BuildRequest(IReadOnlyList<ChatMessage> messages)
    {
        var payload = new List<ChatCompletionMessage>(messages.Count + 1);
        if (!string.IsNullOrWhiteSpace(SystemPrompt))
        {
            payload.Add(new ChatCompletionMessage { Role = ChatRoles.System, Content = SystemPrompt });
        }

        foreach (var message in messages)
        {
            payload.Add(ToCompletionMessage(message));
        }

        return new ChatCompletionRequest
        {
            Model = string.IsNullOrWhiteSpace(Model) ? _options.Model : Model,
            Messages = payload,
            Temperature = _options.Temperature,
            MaxTokens = _options.MaxOutputTokens,
            Tools = BuildTools(),
        };
    }

    /// <summary>把 Core 层消息映射为 OpenAI 协议消息（保留工具调用与工具结果关联信息）。</summary>
    private static ChatCompletionMessage ToCompletionMessage(ChatMessage message)
    {
        if (message.ToolCalls is { Count: > 0 })
        {
            return new ChatCompletionMessage
            {
                Role = message.Role,
                Content = string.IsNullOrEmpty(message.Content) ? null : message.Content,
                ToolCalls = message.ToolCalls.Select(call => new ChatCompletionToolCall
                {
                    Id = call.Id,
                    Function = new ChatCompletionFunctionCall { Name = call.Name, Arguments = call.Arguments },
                }).ToList(),
            };
        }

        if (message.Role == ChatRoles.Tool)
        {
            return new ChatCompletionMessage
            {
                Role = message.Role,
                Content = message.Content,
                ToolCallId = message.ToolCallId,
            };
        }

        return new ChatCompletionMessage { Role = message.Role, Content = message.Content };
    }

    /// <summary>把工具定义转换为协议格式；未配置工具时返回 null（请求不携带 tools 字段）。</summary>
    private IReadOnlyList<ChatCompletionTool>? BuildTools()
    {
        if (Tools is null || Tools.Count == 0)
        {
            return null;
        }

        var tools = new List<ChatCompletionTool>(Tools.Count);
        foreach (var tool in Tools)
        {
            JsonElement parameters;
            try
            {
                using var document = JsonDocument.Parse(tool.ParametersJson);
                parameters = document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"工具 {tool.Name} 的参数 Schema 不是合法 JSON。", ex);
            }

            tools.Add(new ChatCompletionTool
            {
                Function = new ChatCompletionFunctionDefinition
                {
                    Name = tool.Name,
                    Description = tool.Description,
                    Parameters = parameters,
                },
            });
        }

        return tools;
    }

    private Uri BuildEndpoint()
    {
        var baseUrl = _options.BaseUrl.TrimEnd('/');
        return new Uri($"{baseUrl}/chat/completions", UriKind.Absolute);
    }

    private ChatReply ParseReply(string body, IReadOnlyList<ChatMessage> messages, TimeSpan duration)
    {
        ChatCompletionResponse? completion;
        try
        {
            completion = JsonSerializer.Deserialize<ChatCompletionResponse>(body, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new LlmResponseException("大模型返回内容不是合法的 JSON。", ex);
        }

        var choice = completion?.Choices?.FirstOrDefault();
        if (choice?.Message is null)
        {
            throw new LlmResponseException("大模型返回内容缺少 choices[0].message，无法获取回复。");
        }

        var content = choice.Message.Content ?? string.Empty;
        var toolCalls = MapToolCalls(choice.Message.ToolCalls);
        var usage = completion!.Usage is { } value
            ? new TokenUsage(value.PromptTokens, value.CompletionTokens)
            : EstimateUsage(messages, content);

        return new ChatReply
        {
            Content = content,
            ToolCalls = toolCalls,
            Model = completion.Model ?? _options.Model,
            FinishReason = choice.FinishReason,
            Usage = usage,
            Duration = duration,
        };
    }

    /// <summary>从响应消息中提取工具调用；缺失函数名称时按非法响应处理。</summary>
    private static IReadOnlyList<ToolCall>? MapToolCalls(IReadOnlyList<ChatCompletionToolCall>? calls)
    {
        if (calls is null || calls.Count == 0)
        {
            return null;
        }

        var result = new List<ToolCall>(calls.Count);
        for (var i = 0; i < calls.Count; i++)
        {
            var call = calls[i];
            var name = call.Function?.Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new LlmResponseException("大模型返回的 tool_calls 缺少函数名称。");
            }

            // 个别兼容服务不返回调用 ID，此时生成兜底 ID 以保证 tool 结果消息可关联。
            var id = string.IsNullOrWhiteSpace(call.Id) ? $"call_{i}_{Guid.NewGuid():N}" : call.Id;
            result.Add(new ToolCall(id, name, call.Function?.Arguments ?? "{}"));
        }

        return result;
    }

    private TokenUsage EstimateUsage(IReadOnlyList<ChatMessage> messages, string replyContent)
    {
        if (!_options.EstimateUsageWhenMissing)
        {
            return TokenUsage.Zero;
        }

        var inputTokens = TokenEstimator.Estimate(messages)
            + (string.IsNullOrWhiteSpace(SystemPrompt) ? 0 : TokenEstimator.EstimateText(SystemPrompt) + 4);
        var outputTokens = TokenEstimator.EstimateText(replyContent);
        _logger.LogDebug(
            "接口未返回 usage，按字符估算 Token：输入 {InputTokens}，输出 {OutputTokens}",
            inputTokens,
            outputTokens);
        return new TokenUsage(inputTokens, outputTokens) { IsEstimated = true };
    }

    private static LlmApiException BuildApiException(HttpStatusCode statusCode, string body)
    {
        var (errorCode, detail) = TryReadError(body);
        var message = statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "大模型接口认证失败，请检查 ApiKey 配置。",
            HttpStatusCode.TooManyRequests => "大模型接口调用频率超限或余额不足。",
            _ when (int)statusCode >= 500 => "大模型服务端异常。",
            _ => $"大模型接口返回 HTTP {(int)statusCode}（{statusCode}）。",
        };
        if (!string.IsNullOrWhiteSpace(detail))
        {
            message = $"{message} 详情：{detail}";
        }

        return new LlmApiException(statusCode, errorCode, message, body);
    }

    private static (string? Code, string? Message) TryReadError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object)
            {
                var code = error.TryGetProperty("code", out var codeElement) && codeElement.ValueKind == JsonValueKind.String
                    ? codeElement.GetString()
                    : null;
                var message = error.TryGetProperty("message", out var messageElement) && messageElement.ValueKind == JsonValueKind.String
                    ? messageElement.GetString()
                    : null;
                return (code, message);
            }
        }
        catch (JsonException)
        {
            // 错误响应不是 JSON，忽略解析，使用默认提示。
        }

        return (null, null);
    }

    private TimeSpan GetRetryDelay(int attempt)
    {
        var milliseconds = _options.RetryBaseDelay.TotalMilliseconds * Math.Pow(2, attempt);
        return TimeSpan.FromMilliseconds(Math.Min(milliseconds, 30_000));
    }
}
