using System.Reflection;
using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Core.Attributes;
using ClassIsland.Models.NotificationProviderSettings;
using ClassIsland.Services.NotificationProviders;

namespace AIIsland.Agent.Agent;

/// <summary>下课 / 放学提醒的读取与定制。</summary>
public sealed partial class ToolCatalog
{
    private static void AddReminderTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "get_reminder_settings",
            "读取 ClassIsland 下课提醒和放学提醒的当前配置（文本、遮罩、语音、开关）。",
            "{}",
            false,
            GetReminderSettingsAsync));

        tools.Add(new AgentTool(
            "configure_break_reminder",
            "定制下课提醒：浮层文本、遮罩文本、是否朗读、是否启用。只改传入的字段。",
            "{\"overlay_text\":\"记得喝水，准备下一节课\",\"mask_text\":\"课间休息\",\"speech_enabled\":true}",
            true,
            ConfigureBreakReminderAsync));

        tools.Add(new AgentTool(
            "configure_after_school_reminder",
            "定制放学提醒：通知文本与是否启用。",
            "{\"message\":\"今天的课结束啦，值日生记得擦黑板\",\"enabled\":true}",
            true,
            ConfigureAfterSchoolReminderAsync));
    }

    private static Task<ToolOutcome> GetReminderSettingsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var host = ClassIslandBridge.NotificationHost;
        if (host is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 提醒主机尚未就绪"));
        }

        var breakGuid = ProviderGuid<ClassNotificationProvider>();
        var afterSchoolGuid = ProviderGuid<AfterSchoolNotificationProvider>();
        if (breakGuid == Guid.Empty || afterSchoolGuid == Guid.Empty)
        {
            return Task.FromResult(ToolOutcome.Fail("无法识别 ClassIsland 提醒提供方（GUID 为空），当前版本可能不兼容。"));
        }

        object payload = null;
        Exception error = null;

        UiThread.Run(() =>
        {
            try
            {
                var breakSettings = host.GetNotificationProviderSettings<ClassNotificationSettings>(breakGuid);
                var afterSchoolSettings = host.GetNotificationProviderSettings<AfterSchoolNotificationProviderSettings>(afterSchoolGuid);

                payload = new
                {
                    breakReminder = breakSettings is null
                        ? null
                        : new
                        {
                            enabled = breakSettings.IsClassOffNotificationEnabled,
                            maskText = breakSettings.ClassOffMaskText,
                            overlayText = breakSettings.ClassOffOverlayText,
                            speechEnabled = breakSettings.IsSpeechEnabledOnClassOff
                        },
                    afterSchoolReminder = afterSchoolSettings is null
                        ? null
                        : new
                        {
                            enabled = afterSchoolSettings.IsEnabled,
                            message = afterSchoolSettings.NotificationMsg
                        },
                    hint = breakSettings is null || afterSchoolSettings is null
                        ? "部分提醒设置尚未初始化，请先在 ClassIsland 提醒设置里打开过一次对应提醒。"
                        : null
                };
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });

        if (error is not null)
        {
            return Task.FromResult(ToolOutcome.Fail("读取提醒设置失败：" + error.Message));
        }

        return payload is null
            ? Task.FromResult(ToolOutcome.Fail("读取提醒设置失败：没有获得结果"))
            : Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(payload)));
    }

    private static Task<ToolOutcome> ConfigureBreakReminderAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var host = ClassIslandBridge.NotificationHost;
        if (host is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 提醒主机尚未就绪"));
        }

        var overlayText = JsonUtil.GetString(args, "overlay_text");
        var maskText = JsonUtil.GetString(args, "mask_text");
        var speechEnabled = JsonUtil.GetBool(args, "speech_enabled", false);
        var enabled = JsonUtil.GetBool(args, "enabled", false);

        var hasOverlay = Has(args, "overlay_text");
        var hasMask = Has(args, "mask_text");
        var hasSpeech = Has(args, "speech_enabled");
        var hasEnabled = Has(args, "enabled");

        if (!hasOverlay && !hasMask && !hasSpeech && !hasEnabled)
        {
            return Task.FromResult(ToolOutcome.Fail("没有提供任何要修改的字段（overlay_text / mask_text / speech_enabled / enabled）"));
        }

        var guid = ProviderGuid<ClassNotificationProvider>();
        if (guid == Guid.Empty)
        {
            return Task.FromResult(ToolOutcome.Fail("无法识别 ClassIsland 的「上下课提醒」提供方，当前版本可能不兼容。"));
        }

        ClassNotificationSettings settings = null;
        string failMessage = null;
        Exception error = null;

        UiThread.Run(() =>
        {
            try
            {
                settings = host.GetNotificationProviderSettings<ClassNotificationSettings>(guid);
                if (settings is null)
                {
                    failMessage = "下课提醒设置尚未初始化，请先在 ClassIsland 提醒设置里打开一次「上下课提醒」。";
                    return;
                }

                if (hasOverlay)
                {
                    settings.ClassOffOverlayText = overlayText ?? string.Empty;
                }

                if (hasMask)
                {
                    settings.ClassOffMaskText = maskText ?? string.Empty;
                }

                if (hasSpeech)
                {
                    settings.IsSpeechEnabledOnClassOff = speechEnabled;
                }

                if (hasEnabled)
                {
                    settings.IsClassOffNotificationEnabled = enabled;
                }

                host.WriteNotificationProviderSettings(guid, settings);
                ClassIslandBridge.SettingsService?.SaveSettings("AIIsland Agent：修改下课提醒");
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });

        if (failMessage is not null)
        {
            return Task.FromResult(ToolOutcome.Fail(failMessage));
        }

        if (error is not null)
        {
            return Task.FromResult(ToolOutcome.Fail("修改下课提醒失败：" + error.Message));
        }

        if (settings is null)
        {
            return Task.FromResult(ToolOutcome.Fail("修改下课提醒失败：没有获得设置对象"));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            overlayText = settings.ClassOffOverlayText,
            maskText = settings.ClassOffMaskText,
            speechEnabled = settings.IsSpeechEnabledOnClassOff,
            enabled = settings.IsClassOffNotificationEnabled
        })));
    }

    private static Task<ToolOutcome> ConfigureAfterSchoolReminderAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var host = ClassIslandBridge.NotificationHost;
        if (host is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 提醒主机尚未就绪"));
        }

        var message = JsonUtil.GetString(args, "message");
        var enabled = JsonUtil.GetBool(args, "enabled", false);
        var hasMessage = Has(args, "message");
        var hasEnabled = Has(args, "enabled");

        if (!hasMessage && !hasEnabled)
        {
            return Task.FromResult(ToolOutcome.Fail("没有提供任何要修改的字段（message / enabled）"));
        }

        var guid = ProviderGuid<AfterSchoolNotificationProvider>();
        if (guid == Guid.Empty)
        {
            return Task.FromResult(ToolOutcome.Fail("无法识别 ClassIsland 的「放学提醒」提供方，当前版本可能不兼容。"));
        }

        AfterSchoolNotificationProviderSettings settings = null;
        string failMessage = null;
        Exception error = null;

        UiThread.Run(() =>
        {
            try
            {
                settings = host.GetNotificationProviderSettings<AfterSchoolNotificationProviderSettings>(guid);
                if (settings is null)
                {
                    failMessage = "放学提醒设置尚未初始化，请先在 ClassIsland 提醒设置里打开一次「放学提醒」。";
                    return;
                }

                if (hasMessage)
                {
                    settings.NotificationMsg = message ?? string.Empty;
                }

                if (hasEnabled)
                {
                    settings.IsEnabled = enabled;
                }

                host.WriteNotificationProviderSettings(guid, settings);
                ClassIslandBridge.SettingsService?.SaveSettings("AIIsland Agent：修改放学提醒");
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });

        if (failMessage is not null)
        {
            return Task.FromResult(ToolOutcome.Fail(failMessage));
        }

        if (error is not null)
        {
            return Task.FromResult(ToolOutcome.Fail("修改放学提醒失败：" + error.Message));
        }

        if (settings is null)
        {
            return Task.FromResult(ToolOutcome.Fail("修改放学提醒失败：没有获得设置对象"));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            message = settings.NotificationMsg,
            enabled = settings.IsEnabled
        })));
    }

    private static Guid ProviderGuid<TProvider>()
    {
        var attribute = typeof(TProvider).GetCustomAttribute<NotificationProviderInfo>();
        return attribute?.Guid ?? Guid.Empty;
    }

    private static bool Has(JsonElement args, string name)
    {
        return args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out _);
    }
}
