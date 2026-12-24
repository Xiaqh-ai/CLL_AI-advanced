namespace AIIsland.Agent.Automation;

/// <summary>CASL 全局开关。由设置页或任务对话框修改，持久化在 agent-settings.json。</summary>
public static class CaslFeatureState
{
    public const string DisabledMessage =
        "CASL 已被用户手动禁用。请先在「设置 → AI 智能助理」的 CASL 自动化卡片中打开全局开关后再试；现有 CASL 任务和脚本不会被删除。";

    /// <summary>当前是否启用 CASL。设置存储尚未就绪时默认启用。</summary>
    public static bool IsEnabled =>
        AIIsland.Agent.Plugin.Instance?.SettingsStore?.Current?.EnableCasl ?? true;

    /// <summary>修改全局开关并保存；设置存储不可用时返回 false。</summary>
    public static bool TrySetEnabled(bool enabled)
    {
        var store = AIIsland.Agent.Plugin.Instance?.SettingsStore;
        if (store?.Current is null)
        {
            return false;
        }

        store.Current.EnableCasl = enabled;
        store.Save();
        return true;
    }
}
