using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Abstractions.Services.SpeechService;
using ClassIsland.Shared;

namespace AIIsland.Agent.Infrastructure;

/// <summary>
/// 到 ClassIsland 各类服务的统一入口。
/// 全部使用 <see cref="IAppHost.TryGetService{T}"/> 惰性解析，
/// 这样插件在服务缺失（例如 AIIsland 未安装）时不会抛异常。
/// </summary>
internal static class ClassIslandBridge
{
    public static ILessonsService Lessons => TryGet<ILessonsService>();

    public static IProfileService Profile => TryGet<IProfileService>();

    public static IExactTimeService ExactTime => TryGet<IExactTimeService>();

    public static ISpeechService Speech => TryGet<ISpeechService>();

    public static IUriNavigationService Navigation => TryGet<IUriNavigationService>();

    /// <summary>主界面组件服务（组件配置方案列表 / 当前组件）。</summary>
    public static IComponentsService Components => TryGet<IComponentsService>();

    /// <summary>ClassIsland 设置服务（具体类型，用于读写用户设置）。</summary>
    public static ClassIsland.Services.SettingsService SettingsService =>
        TryGet<ClassIsland.Services.SettingsService>();

    /// <summary>自动化服务：读取/新建 ClassIsland 自动化工作流。</summary>
    public static IAutomationService Automation => TryGet<IAutomationService>();

    /// <summary>行动服务：查询已注册的自动化行动。</summary>
    public static IActionService Actions => TryGet<IActionService>();

    /// <summary>规则集服务：判断 ClassIsland 自动化规则。</summary>
    public static IRulesetService Ruleset => TryGet<IRulesetService>();

    /// <summary>当前生效的设置对象；服务未就绪时为 null。</summary>
    public static ClassIsland.Models.Settings Settings => SettingsService?.Settings;

    /// <summary>提醒主机，用于读写各提醒提供方的设置。</summary>
    public static INotificationHostService NotificationHost => TryGet<INotificationHostService>();

    public static T TryGet<T>() where T : class
    {
        try
        {
            return IAppHost.TryGetService<T>();
        }
        catch
        {
            return null;
        }
    }
}
