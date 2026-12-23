using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Agent.Core.FaultAnalysis;

namespace Agent.Runtime.FaultAnalysis;

/// <summary>
/// 设备故障分析 Agent 的提示词定义：System Prompt 以独立文件维护、运行时加载，
/// 并提供用户消息模板。
/// </summary>
public static class FaultAnalysisPrompts
{
    /// <summary>单个输入字段允许的最大长度，防止超长输入与提示词填充攻击。</summary>
    public const int MaxFieldLength = 200;

    /// <summary>
    /// 输入构造与结果解析共用的 JSON 选项：snake_case 命名（与提示词契约一致），
    /// 解析时忽略大小写，序列化时忽略 null 字段，并保留中文原文（不转义为 \uXXXX）。
    /// </summary>
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>System Prompt 正文文件相对于程序目录（<see cref="AppContext.BaseDirectory"/>）的路径。</summary>
    public const string SystemPromptRelativePath = "FaultAnalysis/Prompts/fault-analysis-system-prompt.md";

    /// <summary>Few-shot 示例文件相对于程序目录（<see cref="AppContext.BaseDirectory"/>）的路径。</summary>
    public const string FewShotRelativePath = "FaultAnalysis/Prompts/fault-analysis-few-shot.md";

    /// <summary>提示词只加载一次，缺失或为空时抛出带路径的异常。</summary>
    private static readonly Lazy<string> LazySystemPrompt = new(LoadSystemPrompt);

    /// <summary>
    /// System Prompt（首次访问时加载并缓存）：正文（角色定义、JSON 契约、风险分级、
    /// 注入防护规则）与 Few-shot 示例分别来自两个独立文件，按顺序拼接后发送给模型。
    /// </summary>
    /// <exception cref="InvalidOperationException">提示词文件不存在或内容为空。</exception>
    public static string SystemPrompt => LazySystemPrompt.Value;

    /// <summary>
    /// 构造用户消息：把故障字段序列化为 snake_case JSON（与 Few-shot 示例的输入格式一致）。
    /// 字段先消毒（尖括号转全角、去除换行）再由序列化器转义引号等字符，
    /// 防止伪造标签或破坏 JSON 结构注入额外指令。
    /// </summary>
    public static string BuildUserPrompt(FaultAnalysisInput input)
    {
        var payload = new
        {
            DeviceName = Sanitize(input.DeviceName),
            AlarmCode = Sanitize(input.AlarmCode),
            AlarmTime = Sanitize(input.AlarmTime),
            DeviceStatus = Sanitize(input.DeviceStatus),
            AlarmDescription = string.IsNullOrWhiteSpace(input.AlarmDescription)
                ? null
                : Sanitize(input.AlarmDescription),
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static string LoadSystemPrompt()
    {
        // 正文与 Few-shot 示例分开维护，加载后拼接为完整 System Prompt。
        var systemPrompt = ReadPromptFile(SystemPromptRelativePath);
        var fewShot = ReadPromptFile(FewShotRelativePath);
        return systemPrompt.TrimEnd() + "\n\n" + fewShot.TrimStart();
    }

    private static string ReadPromptFile(string relativePath)
    {
        var path = Path.Combine(AppContext.BaseDirectory, relativePath);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"故障分析提示词文件不存在：{path}。请确认 FaultAnalysis/Prompts 目录已随程序一起发布。");
        }

        var content = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new InvalidOperationException($"故障分析提示词文件内容为空：{path}。");
        }

        return content;
    }

    private static string Sanitize(string value) => value
        .Replace('<', '＜')
        .Replace('>', '＞')
        .Replace("\r", " ")
        .Replace("\n", " ")
        .Trim();
}
