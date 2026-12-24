using System.Threading.Tasks;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Attributes;
using ClassIsland.Shared;
using Microsoft.Extensions.Logging;
using SystemTools.Services;

namespace SystemTools.Actions;

/// <summary>停止由 Start 行动 / CASL face_monitor_start 启动的后台人脸监控。</summary>
[ActionInfo("SystemTools.FaceExpressionMonitorStop", "停止人脸监控", "\uE71A", false)]
public class FaceExpressionMonitorStopAction(ILogger<FaceExpressionMonitorStopAction> logger) : ActionBase
{
    private readonly ILogger<FaceExpressionMonitorStopAction> _logger = logger;

    protected override async Task OnInvoke()
    {
        _logger.LogDebug("FaceExpressionMonitorStopAction OnInvoke 开始");
        var service = IAppHost.GetService<FaceExpressionMonitorService>();
        await service.StopAsync();
        await base.OnInvoke();
        _logger.LogDebug("FaceExpressionMonitorStopAction OnInvoke 结束");
    }
}
