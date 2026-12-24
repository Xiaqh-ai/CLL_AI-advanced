using AIIsland.Agent.Views;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Models.UriNavigation;
using ClassIsland.Shared;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIIsland.Agent.Services;

/// <summary>
/// 注册独立精简聊天窗口的 URI 路由，供桌面快捷方式通过 ClassIsland 的单实例 IPC 唤醒：
/// <c>classisland://plugins/aiagent/compact</c>。
/// ClassIsland 会把 <c>ClassIsland.exe --uri "classisland://..."</c> 转发到已运行的实例并调用本处理器。
/// </summary>
public sealed class CompactChatActivationService : IHostedService
{
    /// <summary>相对 plugins 域名注册的路径。</summary>
    public const string RoutePath = "aiagent/compact";

    /// <summary>桌面快捷方式使用的完整 URI。</summary>
    public const string ShortcutUri = "classisland://plugins/aiagent/compact";

    private readonly ILogger<CompactChatActivationService> _logger;

    public CompactChatActivationService(ILogger<CompactChatActivationService> logger)
    {
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var navigation = IAppHost.TryGetService<IUriNavigationService>();
            if (navigation is null)
            {
                _logger.LogWarning("AIIsland Agent 精简聊天窗口入口未注册：URI 导航服务尚未就绪");
                return Task.CompletedTask;
            }

            navigation.HandlePluginsNavigation(RoutePath, OnNavigated);
            _logger.LogInformation("AIIsland Agent 精简聊天窗口入口已注册：{Uri}", ShortcutUri);
        }
        catch (Exception ex)
        {
            // 路由注册失败不影响插件其它功能（聊天页面仍可用）。
            _logger.LogWarning(ex, "AIIsland Agent 精简聊天窗口入口注册失败");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void OnNavigated(UriNavigationEventArgs args)
    {
        try
        {
            Dispatcher.UIThread.Post(AgentCompactChatWindow.ShowOrActivate);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "打开 AIIsland Agent 精简聊天窗口失败");
        }
    }
}
