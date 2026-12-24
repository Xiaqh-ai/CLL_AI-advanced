using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AIIsland.Agent.Views;

/// <summary>
/// 由桌面快捷方式（classisland://plugins/aiagent/compact）打开的独立精简聊天窗口。
/// 只保留对话记录、输入发送/停止、图片附件以及上下文开关/长度，复用 <see cref="AgentChatPage"/>
/// 的同一套 AgentService、ConversationStore 与设置；不提供 Skills / 定时任务 / CASL / 语音 / 通知入口。
/// 同一时间只保留一个窗口，重复触发快捷方式会激活已有窗口。
/// </summary>
public sealed class AgentCompactChatWindow : Window
{
    private static AgentCompactChatWindow _current;
    private readonly AgentChatPage _page;

    public AgentCompactChatWindow()
    {
        Title = "AIIsland 对话";
        Width = 500;
        Height = 740;
        MinWidth = 380;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;

        _page = new AgentChatPage(compact: true)
        {
            Margin = new Thickness(12, 8, 12, 8)
        };
        Content = _page;
        TrySetIcon();
        ApplyWindowTheme();
        Opened += (_, _) => ApplyWindowTheme();
        ActualThemeVariantChanged += (_, _) => ApplyWindowTheme();
        Closed += (_, _) =>
        {
            _page.CancelActiveRequest();
            if (ReferenceEquals(_current, this))
            {
                _current = null;
            }
        };
    }

    /// <summary>显示或激活唯一的精简聊天窗口；必须在 UI 线程调用（可从后台线程 Post）。</summary>
    public static void ShowOrActivate()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ShowOrActivate);
            return;
        }

        var existing = _current;
        if (existing is not null && existing.IsVisible)
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }

            existing.Activate();
            return;
        }

        var window = new AgentCompactChatWindow();
        _current = window;
        window.Show();
        window.Activate();
    }

    /// <summary>当前是否有精简窗口实例（测试/诊断用）。</summary>
    public static bool HasOpenWindow => _current is not null;

    private void ApplyWindowTheme()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        Background = new SolidColorBrush(Color.Parse(dark ? "#1E1E1E" : "#F5F5F5"));
    }

    private void TrySetIcon()
    {
        try
        {
            var assemblyPath = typeof(AgentCompactChatWindow).Assembly.Location;
            if (string.IsNullOrWhiteSpace(assemblyPath))
            {
                return;
            }

            var iconPath = Path.Combine(Path.GetDirectoryName(assemblyPath) ?? string.Empty, "icon.png");
            if (!File.Exists(iconPath))
            {
                return;
            }

            using var stream = File.OpenRead(iconPath);
            Icon = new WindowIcon(stream);
        }
        catch
        {
            // 图标只是外观，加载失败不影响窗口。
        }
    }
}
