using System;
using System.Threading;
using System.Threading.Tasks;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Attributes;
using ClassIsland.Shared;
using Microsoft.Extensions.Logging;
using SystemTools.Services;
using SystemTools.Settings;

namespace SystemTools.Actions;

/// <summary>
/// 启动后台低帧率人脸监控。行动本身立即返回，摄像头读取与人脸检测在 SystemTools
/// 的 FaceExpressionMonitorService 后台循环中持续运行，直到 Stop 行动 / CASL face_monitor_stop 停止。
/// </summary>
[ActionInfo("SystemTools.FaceExpressionMonitorStart", "开始人脸监控", "\uE77B", false)]
public class FaceExpressionMonitorStartAction(ILogger<FaceExpressionMonitorStartAction> logger)
    : ActionBase<FaceExpressionMonitorSettings>
{
    private readonly ILogger<FaceExpressionMonitorStartAction> _logger = logger;

    protected override async Task OnInvoke()
    {
        _logger.LogDebug("FaceExpressionMonitorStartAction OnInvoke 开始");
        var service = IAppHost.GetService<FaceExpressionMonitorService>();
        await service.StartAsync(Settings, CancellationToken.None);
        await base.OnInvoke();
        _logger.LogDebug("FaceExpressionMonitorStartAction OnInvoke 结束（监控在后台运行）");
    }
}
