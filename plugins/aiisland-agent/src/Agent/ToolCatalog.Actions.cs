using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;
using Avalonia.Threading;

namespace AIIsland.Agent.Agent;

/// <summary>提醒 / 语音 / 导航等“动作类”工具的实现。</summary>
public sealed partial class ToolCatalog
{
    /// <summary>注册提醒 / 语音 / 导航工具。</summary>
    private static void AddActionTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "send_notification",
            "通过 ClassIsland 原生提醒系统弹出提醒（遮罩 + 浮层，可选语音朗读）。",
            "{\"title\":\"上课提醒\",\"body\":\"下节课是数学，请准备好课本\",\"speak\":true}",
            true,
            SendNotificationAsync));

        tools.Add(new AgentTool(
            "speak",
            "调用 ClassIsland 语音服务朗读一段文字（进入语音队列，受 ClassIsland 语音设置约束）。",
            "{\"text\":\"同学们，距离下课还有五分钟\"}",
            true,
            SpeakAsync));

        tools.Add(new AgentTool(
            "navigate",
            "打开 ClassIsland 内部页面，只接受 classisland:// 开头的地址（例如 classisland://app/settings）。",
            "{\"url\":\"classisland://app/settings\"}",
            true,
            NavigateAsync));
    }

    private static Task<ToolOutcome> SendNotificationAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var body = JsonUtil.GetString(args, "body");
        if (string.IsNullOrWhiteSpace(body))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 body（提醒正文）"));
        }

        var title = JsonUtil.GetString(args, "title", "AIIsland Agent");
        var speak = JsonUtil.GetBool(args, "speak");

        var provider = AgentNotificationProvider.Instance;
        if (provider is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 提醒提供方尚未就绪"));
        }

        if (!provider.Show(title, body, speak))
        {
            return Task.FromResult(ToolOutcome.Fail("提醒没有显示成功：ClassIsland 提醒系统尚未就绪或被禁用。"));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            title,
            body,
            speech = speak
        })));
    }

    private static Task<ToolOutcome> SpeakAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var text = JsonUtil.GetString(args, "text");
        if (string.IsNullOrWhiteSpace(text))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 text（要朗读的文字）"));
        }

        var speech = ClassIslandBridge.Speech;
        if (speech is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 语音服务尚未就绪"));
        }

        UiThread.Run(() => speech.EnqueueSpeechQueue(text));
        return Task.FromResult(ToolOutcome.Ok("已加入语音队列（是否真正播报取决于 ClassIsland 语音设置）。"));
    }

    private static Task<ToolOutcome> NavigateAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var url = JsonUtil.GetString(args, "url");
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少或非法的参数 url"));
        }

        if (!string.Equals(uri.Scheme, "classisland", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(ToolOutcome.Fail("只允许打开 classisland:// 开头的应用内地址"));
        }

        var navigation = ClassIslandBridge.Navigation;
        if (navigation is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 导航服务尚未就绪"));
        }

        var navigated = false;
        string error = null;

        void DoNavigate()
        {
            try
            {
                navigation.Navigate(uri);
                navigated = true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }

        UiThread.Run(DoNavigate);

        return Task.FromResult(navigated
            ? ToolOutcome.Ok("已打开 " + uri)
            : ToolOutcome.Fail("导航请求失败：" + (error ?? uri.ToString())));
    }
}
