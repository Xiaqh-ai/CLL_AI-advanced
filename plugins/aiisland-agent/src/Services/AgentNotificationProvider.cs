using AIIsland.Agent.Infrastructure;
using ClassIsland.Core.Abstractions.Services.NotificationProviders;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Models.Notification;

namespace AIIsland.Agent.Services;

/// <summary>
/// AI 生成的提醒通过 ClassIsland 原生提醒系统展示，
/// 因此会遵循用户在「提醒」设置里对 AIIsland Agent 的开关、音效与语音设置。
/// </summary>
[NotificationProviderInfo(
    "9C0E5A47-3B21-4E7D-9A9C-1F5B2D8E6C31",
    "AIIsland Agent",
    "\uE8BD",
    "由 AIIsland Agent 的 AI 智能助理生成的提醒")]
public sealed class AgentNotificationProvider : NotificationProviderBase
{
    public AgentNotificationProvider()
    {
        Instance = this;
    }

    public static AgentNotificationProvider Instance { get; private set; }

    /// <summary>显示一条提醒。可在任意线程调用；返回是否成功提交给提醒系统。</summary>
    public bool Show(string title, string body, bool speak)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        var maskText = string.IsNullOrWhiteSpace(title) ? "AIIsland Agent" : title;

        var request = new NotificationRequest
        {
            MaskContent = NotificationContent.CreateTwoIconsMask(maskText),
            OverlayContent = NotificationContent.CreateSimpleTextContent(body, content =>
            {
                content.IsSpeechEnabled = speak;
                content.SpeechContent = body;
                content.Duration = TimeSpan.FromSeconds(8);
            })
        };

        try
        {
            ShowNotification(request);
            return true;
        }
        catch (Exception)
        {
            // 提醒系统尚未就绪时静默失败，不影响对话本身。
            return false;
        }
    }
}
