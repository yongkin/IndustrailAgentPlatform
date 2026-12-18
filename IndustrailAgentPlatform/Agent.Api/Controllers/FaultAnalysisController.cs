using System.ComponentModel.DataAnnotations;
using Agent.Core.FaultAnalysis;
using Agent.Core.Llm;
using Microsoft.AspNetCore.Mvc;

namespace Agent.Api.Controllers;

/// <summary>
/// 设备故障分析接口：提交一条设备报警，返回结构化故障分析报告。
/// </summary>
[ApiController]
[Route("api/fault")]
public sealed class FaultAnalysisController : ControllerBase
{
    private readonly IFaultAnalysisAgent _agent;

    /// <summary>初始化控制器。</summary>
    public FaultAnalysisController(IFaultAnalysisAgent agent)
    {
        _agent = agent;
    }

    /// <summary>分析一条设备报警，返回故障现象 / 可能原因 / 需采集数据 / 排查建议 / 风险等级。</summary>
    [HttpPost("analyze")]
    public async Task<ActionResult<FaultAnalysisResult>> AnalyzeAsync(
        [FromBody] FaultAnalysisRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _agent.AnalyzeAsync(
                new FaultAnalysisInput
                {
                    DeviceName = request.DeviceName,
                    AlarmCode = request.AlarmCode,
                    AlarmTime = request.AlarmTime,
                    DeviceStatus = request.DeviceStatus,
                    AlarmDescription = request.AlarmDescription,
                },
                cancellationToken);

            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "输入无效",
                detail: ex.Message);
        }
        catch (LlmException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "故障分析失败",
                detail: ex.Message);
        }
    }
}

/// <summary>故障分析请求。</summary>
public sealed record FaultAnalysisRequest
{
    /// <summary>设备名称，例如“3号堆垛机”。</summary>
    [Required(ErrorMessage = "deviceName 不能为空。")]
    [MaxLength(200, ErrorMessage = "deviceName 长度不能超过 200 个字符。")]
    public string DeviceName { get; init; } = string.Empty;

    /// <summary>报警代码，例如“E102”。</summary>
    [Required(ErrorMessage = "alarmCode 不能为空。")]
    [MaxLength(200, ErrorMessage = "alarmCode 长度不能超过 200 个字符。")]
    public string AlarmCode { get; init; } = string.Empty;

    /// <summary>报警时间，例如“2026-12-07 10:30”。</summary>
    [Required(ErrorMessage = "alarmTime 不能为空。")]
    [MaxLength(200, ErrorMessage = "alarmTime 长度不能超过 200 个字符。")]
    public string AlarmTime { get; init; } = string.Empty;

    /// <summary>设备状态，例如“故障停机”。</summary>
    [Required(ErrorMessage = "deviceStatus 不能为空。")]
    [MaxLength(200, ErrorMessage = "deviceStatus 长度不能超过 200 个字符。")]
    public string DeviceStatus { get; init; } = string.Empty;

    /// <summary>报警描述（可选），例如“安全门未关闭”。</summary>
    [MaxLength(200, ErrorMessage = "alarmDescription 长度不能超过 200 个字符。")]
    public string? AlarmDescription { get; init; }
}
