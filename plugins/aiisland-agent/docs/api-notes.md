# ClassIsland 2.1.0.1 插件 API 调研笔记（面向 AIIsland.Agent）

> 目标：给出插件可直接使用的 C# 事实（类型全名、可见性、成员签名、默认值、GUID、是否需要额外保存/刷新），用于指导写代码。
> 调研对象：ClassIsland 2.1.0.1 安装目录下的 `ClassIsland.Core.dll`、`ClassIsland.Shared.dll`、`ClassIsland.Shared.IPC.dll`、`ClassIsland.dll`（主程序集）。
> 方法：用 Mono.Cecil 反编译脚本（`dump2/dump3/dump8/find-type` 等，开发用脚本未随仓库分发）+ 自写 IL/属性可见性/默认值提取脚本（Cecil 读取程序集）。所有“出处”均为该目录程序集里的 IL 偏移或脚本输出。**未运行 dotnet build，未修改插件源码。**
> 结论中标注“需实测”的条目表示二进制证据不足以 100% 定论（多与运行时线程/时序有关）。

---

## 0. 结论速览（TL;DR）

1. **插件公共 API 程序集只有 3 个**：`ClassIsland.Core`、`ClassIsland.Shared`、`ClassIsland.Shared.IPC`（参考插件 `ClassIsland.AISmartClass.dll` 的 AssemblyRef 只有这三个 ClassIsland 程序集，见 §1.2）。`SettingsService`、`Settings`、`ClassNotificationSettings`、`AfterSchoolNotificationProviderSettings` 等**全部在 `ClassIsland.dll` 主程序集里**，不属于插件公共 API。
2. 现有 `AIIsland.Agent/AIIsland.Agent.csproj` **没有引用 `ClassIsland.dll`**，因此 `ClassIslandBridge.cs` 里对 `ClassIsland.Services.SettingsService` / `ClassIsland.Models.Settings` 的直接引用目前**无法编译**。两条路线见 §1.3（推荐：补 `<Reference Include="ClassIsland">`，运行时由默认 ALC 解析，IL 已证实可行；或全反射）。
3. 直接改 `SettingsService.Settings.X = v`：**会自动保存**（每次属性变更同步写 `Settings.json`）。改嵌套字典/集合（`NotificationProvidersSettings` 等）就地修改**不会**触发保存，需要手动 `SaveSettings()`。
4. `INotificationHostService.GetNotificationProviderSettings<T>/WriteNotificationProviderSettings<T>` 可用（public，泛型），但 **`T` 必须是 `ClassIsland.dll` 里的设置类型**；`Write` **只写内存字典，不落盘、不重建 provider 缓存**。要在运行中生效必须 `Get` 到**同一个实例**后原地改属性（provider 的 `Settings` 缓存与此实例同一对象），再 `SaveSettings`。
5. 课表编辑：`ClassInfo.SubjectId / Index / IsEnabled / IsChangedClass`、`ClassPlan.Classes`（get/set public）、`Profile.Subjects`、`TimeLayoutItem.StartTime/EndTime` 均**可写**；`ClassInfo.IsEmpty` **只有 private setter（不可直接写）**；改档案后必须 `IProfileService.SaveProfile()` 才会落盘（`SaveProfile()` 在 `_isProfileLoaded==false` 时是 no-op）。改完后 ClassIsland 下一次主计时器 tick 就会读取到新值（`ProcessLessons` 每 tick 读 `CurrentClassPlan.Classes`），UI 由 `ClassesChanged`/`PropertyChanged` 通知，**不需要额外刷新**。
6. 课程提醒真实生效链路：总开关 `Settings.IsNotificationEnabled`（`NotificationHostService.ShowNotificationAsync` IL 读取）→ provider/channel 级 `NotificationSettings`（`Settings.NotificationProvidersEnableStates/NotifySettings/NotificationChannelsNotifySettings`）→ provider 自身设置（`ClassNotificationSettings`/`AfterSchoolNotificationProviderSettings`）。而 `Settings.IsClassPrepareNotificationEnabled`、`Settings.IsClassChangingNotificationEnabled`、`Settings.IsClassOffNotificationEnabled`、`Settings.ClassPrepareNotifySeconds` 在 2.1.0.1 中**除自身 getter/setter/ctor 外没有任何 IL 读取点**（大概率遗留/仅 UI 绑定），改它们对提醒行为基本无效（需实测）。
7. `AddHostedService<T>()` **可用**（ClassIsland 自己就用它注册 `MemoryWatchDogService` 和所有 notification provider；插件 `Initialize` 拿到的就是 host builder 的 `IServiceCollection`，且 `IHost` 在插件初始化之后才 `Build()/StartAsync()`）。`IAutomationService` **不适合**承载插件定时任务（只有 Workflows/Configs/SaveConfig/RefreshConfigs，不是 IHostedService，没有注册周期回调的 API）。

---

## 1. 程序集 / API 边界（先看这一节，决定后面所有代码怎么写）

### 1.1 版本与 API 版本

| 事实 | 值 | 出处 |
|---|---|---|
| `ClassIsland.Core` AssemblyVersion | `2.1.0.1` | `ClassIsland.Core.dll` 的 AssemblyRef/AssemblyName |
| `ClassIsland.Shared` / `ClassIsland.Shared.IPC` | `2.1.0.1` | 同上 |
| 插件 API 版本（`IAppHost.CoreVersion`） | `2.0.0.0`（`new Version(2,0,0,0)`） | `ClassIsland.Shared.dll` `IAppHost::.cctor` IL_0000–IL_0009 |
| manifest 最低 apiVersion | `2.0.0.0`，低于则拒绝加载（抛异常） | `ClassIsland.dll` `PluginService::InitializePlugins` IL_01DF–IL_0247 |
| AIIsland.Agent manifest 现为 | `apiVersion: 2.0.0.0` | `AIIsland.Agent/manifest.yml` |

### 1.2 哪些程序集属于插件 API（重要）

`ClassIsland.AISmartClass.dll`（现成可用的插件）的程序集引用中，ClassIsland 相关的**只有**：

```
ClassIsland.Core, Version=2.0.0.2
ClassIsland.Shared, Version=2.0.0.2
ClassIsland.Shared.IPC, Version=2.0.0.2
```

（用 Cecil 读 `ClassIsland.AISmartClass.dll` 的 AssemblyReferences 得到；它**没有**引用 `ClassIsland` 主程序集。）

类型归属实测（`find-type` / 属性 dump）：

| 类型（全名） | 所在程序集 | 可见性 | 插件能否直接编译引用 |
|---|---|---|---|
| `ClassIsland.Services.SettingsService` | **ClassIsland.dll（主）** | `public class` | ❌ 需额外引用主程序集/反射 |
| `ClassIsland.Models.Settings` | **ClassIsland.dll（主）** | `public class` | ❌ 同上 |
| `ClassIsland.Models.NotificationProviderSettings.ClassNotificationSettings` | **ClassIsland.dll（主）** | `public class` | ❌ 同上 |
| `ClassIsland.Models.NotificationProviderSettings.AfterSchoolNotificationProviderSettings` | **ClassIsland.dll（主）** | `public class` | ❌ 同上 |
| `ClassIsland.Models.IClassNotificationSettings` | **ClassIsland.dll（主）** | `public interface` | ❌ 同上 |
| `ClassIsland.Services.NotificationProviders.ClassNotificationProvider` | **ClassIsland.dll（主）** | `public class` | ❌ 同上 |
| `ClassIsland.Core.Abstractions.Services.ILessonsService` | ClassIsland.Core | `public interface` | ✅ |
| `ClassIsland.Core.Abstractions.Services.INotificationHostService` | ClassIsland.Core | `public interface` | ✅ |
| `ClassIsland.Core.Abstractions.Services.IProfileService` | ClassIsland.Core | `public interface` | ✅ |
| `ClassIsland.Shared.IPC.Abstractions.Services.IPublicProfileService` | ClassIsland.Shared.IPC | `public interface` | ✅ |
| `ClassIsland.Shared.IPC.Abstractions.Services.IPublicLessonsService` | ClassIsland.Shared.IPC | `public interface` | ✅ |
| `ClassIsland.Shared.Models.Profile.*`（Profile/ClassPlan/ClassInfo/Subject/TimeLayout/TimeLayoutItem/TimeRule/OrderedSchedule/ClassPlanGroup） | ClassIsland.Shared | `public` | ✅ |
| `ClassIsland.Shared.Models.Notification.NotificationSettings` / `NotificationProviderRegisterInfo` | ClassIsland.Shared | `public` | ✅ |
| `ClassIsland.Shared.IAppHost` | ClassIsland.Shared | `public interface`（含 static 成员） | ✅ |
| `ClassIsland.Shared.ComponentModels.ObservableDictionary<TKey,TValue>` | ClassIsland.Shared | `public class` | ✅ |
| `ClassIsland.Core.Attributes.NotificationProviderInfo` / `NotificationChannelInfo` | ClassIsland.Core | `public class : Attribute` | ✅ |
| `ClassIsland.Core.Abstractions.Services.NotificationProviders.NotificationProviderBase` / `NotificationProviderBase<T>` | ClassIsland.Core | `public abstract class` | ✅ |

> 主程序集 `ClassIsland.dll` 是应用本身（`ClassIsland.Desktop.exe` 通过 `ClassIsland.Desktop.dll` 引用并加载它），不是 SDK 的一部分；官方插件 SDK 只含 Core/Shared/IPC。

### 1.3 `ClassIsland.dll` 里的类型能不能用？（两种可行做法）

**运行时可行性（IL 证据）**：插件由 `ClassIsland.PluginLoadContext` 加载，`Load(AssemblyName)` 的解析顺序是：
1. WinRT 依赖 → 返回 null；
2. 插件的 manifest 依赖插件的 ALC → 从依赖插件加载；
3. 插件目录里的 `AssemblyDependencyResolver` 命中 → `LoadFromAssemblyPath`；
4. **都不命中 → `return null`，回落到默认 ALC**（`ClassIsland.dll` 就在默认 ALC 里，由 Desktop 启动器加载）。

出处：`ClassIsland.dll` `PluginLoadContext::Load` IL_0000–IL_00B7（末尾 `ldnull; ret`）；`ClassIsland.Desktop.dll` 引用 `ClassIsland, Version=2.1.0.1`。

因此**补一条程序集引用后可以直接用**（编译器会解析到主程序集，运行时由默认 ALC 满足；版本必须与构建时一致）：

```xml
<ItemGroup>
  <Reference Include="ClassIsland">
    <HintPath>$(ClassIslandDir)\ClassIsland.dll</HintPath>
    <Private>false</Private>
  </Reference>
</ItemGroup>
```

- 优点：代码干净，`SettingsService`/`Settings`/`ClassNotificationSettings` 全可强类型使用。
- 代价：**不属于官方插件 API**（apiVersion 只覆盖 Core/Shared/IPC 2.0.0.0），ClassIsland 升级/重命名类型时可能直接 `TypeLoadException`。建议：只引用、不打包（`<Private>false</Private>`，同其它 ClassIsland 程序集），并在 README 写清版本约束。
- 当前项目现状：`AIIsland.Agent.csproj` 未引用 `ClassIsland.dll`，但 `src/Infrastructure/ClassIslandBridge.cs` 已直接使用 `ClassIsland.Services.SettingsService`、`ClassIsland.Models.Settings` → **现在的代码不能编译**（CS0234 / 找不到命名空间）。写代码前先补引用，或改走全反射。

**全反射做法（不引用主程序集）**：`IAppHost.Host` 是 public static `IHost`，`IAppHost.TryGetService<T>()`/`GetService<T>()` 都是 public static（且**无泛型约束**）；可以：

```csharp
var t = Assembly.Load("ClassIsland").GetType("ClassIsland.Services.SettingsService", throwOnError: true);
var svc = IAppHost.Host.Services.GetService(t);                 // 需要 using ClassIsland.Shared;
var settings = t.GetProperty("Settings").GetValue(svc);
settings.GetType().GetProperty("Opacity").SetValue(settings, 0.85); // setter 内会触发 PropertyChanged → 自动保存
```

注意：反射写属性**同样会触发** `INotifyPropertyChanged`，所以自动保存机制照样生效。

> 推荐策略：**主程序集引用 + 少量强类型**（Settings/提醒设置），Core/Shared 的公开 API 正常用。若坚持“零风险、不引用主程序集”，则所有 Settings/提醒设置读写都要走反射（见 §9）。

### 1.4 服务解析入口 `IAppHost`（ClassIsland.Shared，public）

```csharp
public interface IAppHost
{
    public static Version CoreVersion;   // public static field, 2.0.0.0
    public static IHost Host;            // public static field, public IHost
    public static T GetService<T>();     // 服务不存在时抛 ArgumentException("Service X is null!")
    public static T TryGetService<T>();  // 服务不存在时返回 null（引用类型；值类型会 NRE）
}
```

出处：`ClassIsland.Shared.dll` 接口成员 dump；`GetService`/`TryGetService` IL；`IAppHost::.cctor` 把 `CoreVersion` 设为 2.0.0.0。

**时序（务必注意）**：
- `IAppHost.Host` 在 `App.DesktopLifetimeOnStartup` 里 `Host.CreateDefaultBuilder()...Build()` 之后才赋值（`stsfld IAppHost::Host`，IL_0870），随后 `IHost.StartAsync()`（IL_1236）。
- 插件 `PluginBase.Initialize(HostBuilderContext, IServiceCollection)` 在 `App.ConfigureServices` 内、`Build()` **之前**被调用（`App.ConfigureServices` 末尾 IL_0879 调 `PluginService.InitializePlugins`；`PluginBase::Initialize(HostBuilderContext,IServiceCollection)` 在 `PluginService.InitializePlugins` IL_0403）。
- 结论：**在 `Plugin.Initialize` 里不要用 `IAppHost.GetService/TryGetService`**（Host 还是 null → `GetService` 抛 ArgumentException、`TryGetService` 返回 null）。Host 启动后（例如 hosted service 的 `StartAsync`、设置页按钮回调、AI 工具执行时）才可解析。
- 插件注册的类会被放进同一个容器：`PluginService.InitializePlugins` IL_0408–IL_0425 把插件实例以 `AddSingleton(Type, object)` 加入 `IServiceCollection`，因此插件的类**可以构造函数注入** `ILessonsService`/`IProfileService`/`INotificationHostService` 等。

---

## 2. `ClassIsland.Services.SettingsService`

**类型**：`public class ClassIsland.Services.SettingsService : Object, INotifyPropertyChanged`（`public`，但在 `ClassIsland.dll` 主程序集，见 §1）。

成员（Cecil dump，除注明外均 public）：

| 成员 | 签名 | 可见性 | 说明/出处 |
|---|---|---|---|
| `Settings` | `public ClassIsland.Models.Settings Settings { get; set; }` | get/set 都 public | 当前生效设置对象。setter 用 `SetField` 触发 PropertyChanged（`set_Settings` IL） |
| `SaveSettings` | `public void SaveSettings(string note = null)` | public | 立即把 `Settings` 序列化写到 `<AppRootFolder>\Settings.json`（`SaveSettings` IL：`CommonDirectories::get_AppRootFolderPath` + `"Settings.json"` + `ConfigureFileHelper::SaveConfig`）。`note` 只用于日志文本 |
| `LoadSettingsAsync` | `public Task LoadSettingsAsync()` | public | 启动时加载 `Settings.json`；若文件不存在跳过（保留 `new Settings()` 默认值） |
| `GetPropertyInfoByName` | `public static PropertyInfo GetPropertyInfoByName(string name)` | public static | 反射缓存取属性 |
| `AddSettingsOverlay` | `public bool AddSettingsOverlay(Guid guid, string name, object value)` | public | 设置覆盖层（写入 `Settings.SettingsOverlays`），第三方插件可用（仅供高级用途） |
| `RemoveSettingsOverlay` | `public bool RemoveSettingsOverlay(Guid guid, string name)` | public | 移除覆盖层 |
| `SettingsChanged` | `private void SettingsChanged(string propertyName)` | **private** | 自动保存处理器，见下 |
| `SkipMigration` / `WillMigrate*` | `bool` 属性 | `SkipMigration` private get/set；`WillMigrateProfileTrustedState`/`WillMigrateInitTutorial` public | 迁移开关 |
| 注册方式 | `services.AddSingleton<SettingsService>(...)`（**以具体类型注册**） | — | `App.ConfigureServices` IL_0001。→ `IAppHost.TryGetService<ClassIsland.Services.SettingsService>()` 能拿到 |

### 2.1 是否需要手动保存？—— 分两种情况

**自动保存（无需手动）**：`LoadSettingsAsync` 在加载完成后执行
`Settings.PropertyChanged += <LoadSettingsAsync>b__23_0`（IL_00AA–IL_00BB），处理器调用 `SettingsChanged(propertyName)`；`SettingsChanged`（IL_0040 起）逻辑：
- 跳过带 `[JsonIgnore]` 的属性（IL_002C–IL_003F：`GetCustomAttribute<JsonIgnoreAttribute>` 命中则 return）；
- 别的属性一律 `SaveSettings(propertyName)`（IL_0040–IL_0047），同步写盘。

⇒ **直接改 `SettingsService.Settings.<属性> = 值` 会立即落盘**，不需要再调 `SaveSettings()`。
副作用：每次属性 set 都写一次 `Settings.json`（大量批量修改会多次写盘）；且该订阅只在 `LoadSettingsAsync` 执行后存在（启动早期/设计模式没有自动保存），`SaveSettings` 在 `Design.IsDesignMode` 时直接 return（IL_0000–IL_0007）。

**不会自动保存（需手动 `SaveSettings()`）**：修改 `Settings` 里**嵌套的对象/集合/字典**，例如 `Settings.NotificationProvidersSettings[...] = ...`、`Settings.NotificationProvidersEnableStates[...] = ...`、`Settings.NotificationProvidersPriority.Add(...)`。因为这些变更只触发子对象的 `CollectionChanged`/`PropertyChanged`，不会触发 `Settings.PropertyChanged`（`Settings` 构造函数里没有任何子对象事件订阅，IL 中 `add_` 命中为 0）。此时必须在改完后调 `settingsService.SaveSettings("AIIsland Agent 修改提醒设置")`。

### 2.2 示例：读/写设置（强类型，需引用主程序集）

```csharp
using ClassIsland.Shared;                 // IAppHost
using ClassIsland.Services;               // SettingsService（主程序集）
using ClassIsland.Models;                 // Settings（主程序集）

var settingsService = IAppHost.GetService<SettingsService>();
var settings = settingsService.Settings;

// 读
var speechVolume = settings.SpeechVolume;       // double, 默认 1.0
var opacity     = settings.Opacity;             // double, 默认 0.5
var isNotify    = settings.IsNotificationEnabled; // bool, 默认 true

// 写（setter 会触发 PropertyChanged → 自动保存）
settings.SpeechVolume = 0.8;
settings.Opacity = 0.75;
settings.IsNotificationEnabled = false;

// 若批量/嵌套修改，最后手动兜底一次（对直接属性修改是多余的，但无害）
settingsService.SaveSettings("AIIsland Agent 修改设置");
```

反射版（不引用主程序集）见 §1.3 / §9。

---

## 3. `ClassIsland.Models.Settings` 白名单（适合暴露给 AI 的设置项）

**类型**：`public class ClassIsland.Models.Settings : ObservableRecipient, ILessonControlSettings, INotifyPropertyChanged, INotificationSettings, IGlobalSpeechSettings`（`ClassIsland.dll`）。所有属性 getter/setter 均 public（Cecil `-NoCompilerGenerated` 属性 dump）。

默认值来源：`Settings::.ctor` IL 逐字段赋值反推（未出现在 ctor 的字段即 CLR 默认值 `0/false/null`）。**注意**：这是“全新安装”的默认值；用户已有 `Settings.json` 时以文件为准。

| 属性 | 类型 | ctor 默认值 | 含义 | 实际生效证据 |
|---|---|---|---|---|
| `IsNotificationEnabled` | bool | `true` | 提醒总开关 | `NotificationHostService.ShowNotificationAsync` IL_001A 读取；另有 `ShowNotification` 用 |
| `IsSpeechEnabled` | bool | `true` | 语音播报总开关 | `SpeechService` 各实现读取（如 `SystemSpeechService`、EdgeTTS/GptSoVits 的播放循环） |
| `SpeechVolume` | double | `1.0` | 语音音量 | `EdgeTtsService/ProcessPlayerList`、`GptSoVitsService/ProcessPlayerList`、`SystemSpeechService.EnqueueSpeechQueue` 读取 |
| `SpeechSource` | int | 0 | 语音源（0=系统 TTS 等） | `Settings` 字段，UI/语音服务使用（具体枚举需实测） |
| `SelectedSpeechProvider` | string | `"classisland.speech.edgeTts"` | 选中的语音提供方 id | 语音服务选择 |
| `Opacity` | double | `0.5` | 主界面背景不透明度 | XAML 绑定（视觉），`SettingsInfo("背景不透明度")` |
| `Scale` | double | `1.0` | 主界面缩放 | XAML 绑定（视觉），`SettingsInfo("界面缩放")` |
| `ShowDate` | bool | `true` | 主界面显示日期 | 主界面 XAML 绑定 |
| `IsCountdownEnabled` | bool | `true` | 显示倒计时 | `ClassIsland.Core.Controls.LessonsControls.LessonControlExpanded` 通过 `ILessonControlSettings.IsCountdownEnabled` 读取 |
| `CountdownSeconds` | int | `60` | 倒计时阈值（秒） | 课程组件设置 |
| `ShowExtraInfoOnTimePoint` | bool | `true` | 时间点显示额外信息 | `ILessonControlSettings` |
| `ExtraInfoType` | int | 0 | 额外信息类型 | `ILessonControlSettings` |
| `ExtraInfo4ShowSecondsSeconds` | int | `300` | 显示秒数阈值 | ctor |
| `ScheduleSpacing` | double | `1.0` | 课程表行距 | ctor |
| `ShowCurrentLessonOnlyOnClass` | bool | false | 上课时才显示当前课 | ctor（未赋值 → false） |
| `IsNonExactCountdownEnabled` | bool | false | 非精确倒计时 | ctor（未赋值 → false） |
| `IsNotificationEffectEnabled` | bool | `true` | 提醒特效开关 | `INotificationSettings`，NotificationWorkerService 使用 |
| `IsNotificationSoundEnabled` | bool | `true` | 提醒音效开关 | 同上 |
| `NotificationSoundPath` | string | `""` | 提示音文件 | 同上 |
| `IsNotificationTopmostEnabled` | bool | `true` | 提醒窗口置顶 | 同上 |
| `NotificationSoundVolume` | double | `1.0` | 音效音量 | ctor |
| `HideOnClass` | bool | false | 上课时隐藏主界面 | ctor（未赋值 → false） |
| `HideOnFullscreen` | bool | false | 全屏时隐藏 | ctor（未赋值 → false） |
| `HideMode` | int | 0 | 隐藏模式 | ctor |
| `Theme` | int | `2` | 主题（0=跟随系统,1=明亮,2=黑暗），`SettingsInfo("应用主题", …, (跟随系统, 明亮, 黑暗), 1)` | ctor |
| `PrimaryColor` / `SecondaryColor` | Avalonia `Color` | `DeepSkyBlue` / `Aquamarine` | 强调色 | ctor |
| `IsMainWindowVisible` | bool | `true` | 显示主界面（`SettingsInfo("显示主界面")`） | ctor |
| `Opacity`（同上） | double | 0.5 | — | — |
| `ClassPrepareNotifySeconds` | int | `60` | 准备上课提前秒数 | **2.1.0.1 IL 中无逻辑读取点（除自身 getter/setter/ctor）** ⇒ 改了基本无效（需实测） |
| `IsClassPrepareNotificationEnabled` | bool | `true` | 准备上课提醒开关 | 同上，**无逻辑读取点**（需实测） |
| `IsClassChangingNotificationEnabled` | bool | `true` | 上课/下课提醒开关 | 同上，**无逻辑读取点**（需实测） |
| `IsClassOffNotificationEnabled` | bool | `true` | 下课提醒开关 | 同上，**无逻辑读取点**（需实测） |

> 关于最后 4 项：`scan` 整个 `ClassIsland.dll` 的 IL 引用，`ClassPrepareNotifySeconds` / `IsClassPrepareNotificationEnabled` / `IsClassChangingNotificationEnabled` 只命中 `Settings` 自身的 backing field getter/setter/ctor；`IsClassOffNotificationEnabled` 只命中 `Settings` 自身与 `ClassNotificationSettings`/`ClassNotificationAttachedSettings` 的同名（不同类型）属性。⇒ 这些 `Settings` 字段是遗留/仅 UI 绑定（XAML `Binding` 是反射，不在 IL 中）。**给 AI 暴露时应标注“旧版设置、可能无效”**，真正控制提醒的是 §4/§5 的 provider/channel 设置。

其它不建议暴露的（含隐私/安全/更新/调试）：`IsReportingEnabled`、`IsSentryEnabled`、`DebugGitHubAuthKey`、`IsDebug*`、`UpdateMode`、`SelectedUpdateChannel*`、`TrustedProfileIds`、`SettingsOverlays`、`GptSoVitsSpeechSettings` 内的密钥等。

---

## 4. 下课提醒 / 放学提醒 提醒提供方

两个提供方类都在 **`ClassIsland.dll` 主程序集**，但插件通常只关心 **GUID + 设置类型**（用 `INotificationHostService` 泛型 API 读写设置），不需要引用这两个类（除非要引用设置类型，设置类型也在主程序集）。

### 4.1 `[NotificationProviderInfo]` GUID 与类型

类型 dump（Cecil 反编译特性实参）：

| 类型 | 可见性 | `[NotificationProviderInfo(guid, name, iconGlyph, description)]` |
|---|---|---|
| `ClassIsland.Services.NotificationProviders.ClassNotificationProvider : NotificationProviderBase<ClassNotificationSettings>` | `public class` | **`08F0D9C3-C770-4093-A3D0-02F3D90C24BC`**，名称 `上下课提醒`，描述 `在准备上课、上课和下课时发出醒目提醒，并预告下一节课程。` |
| `ClassIsland.Services.NotificationProviders.AfterSchoolNotificationProvider : NotificationProviderBase<AfterSchoolNotificationProviderSettings>` | `public class` | **`8FBC3A26-6D20-44DD-B895-B9411E3DDC51`**，名称 `放学提醒`，描述 `在当天的课程结束后发出提醒。` |

`ClassNotificationProvider` 上还带 3 个 `[NotificationChannelInfo(guid, name, iconGlyph, description, settingsControlType = null)]`：

| 频道 | GUID | 名称 | 描述 |
|---|---|---|---|
| 准备上课 | **`CDDFE7FF-B904-4C73-B458-82793B2F66E9`** | 准备上课提醒 | 在上课前指定时间发出提醒。 |
| 上课 | **`AFF5B9A4-037C-4A71-8563-C9EA87DDA75C`** | 上课提醒 | 在上课时发出提醒。 |
| 下课 | **`77C9F3FB-0A2A-4B22-BDDF-3C333462B2F9`** | 下课提醒 | 在下课时发出提醒。 |

- `NotificationChannelInfo.AssociatedProviderGuid` 由注册时自动填入（`NotificationProviderRegistryExtensions.Register` IL_010C–IL_0119），插件不用管。
- 这些 GUID 字符串就是 `Settings.NotificationProvidersSettings` 字典的键（`Guid.ToString()`，小写连字符格式；`NotificationHostService.RegisterNotificationProvider` IL_0044–IL_00E8 / `Get/WriteNotificationProviderSettings` IL 均用 `Guid.ToString()` 当 key）。

### 4.2 `ClassNotificationSettings`（上下课提醒设置，主程序集）

**类型**：`public class ClassIsland.Models.NotificationProviderSettings.ClassNotificationSettings : ObservableRecipient, IClassNotificationSettings, INotifyPropertyChanged`。所有属性 get/set public。默认值来自 `ClassNotificationSettings::.ctor` IL。

| 属性 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| `IsClassOnPreparingNotificationEnabled` | bool | `true` | 是否发“准备上课”提醒 |
| `IsClassOnNotificationEnabled` | bool | `true` | 是否发“上课”提醒 |
| `IsClassOffNotificationEnabled` | bool | `true` | 是否发“下课”提醒（`OnBreakingTime` IL_0018 读取） |
| `InDoorClassPreparingDeltaTime` | int | `60` | 室内课提前秒数（`GetSettingsDeltaTime` IL_003C–IL_0047） |
| `OutDoorClassPreparingDeltaTime` | int | `600` | 户外课提前秒数（IL_0048–IL_0053） |
| `ClassOnPreparingText` | string | `准备上课，请回到座位并保持安静，做好上课准备。` | 准备上课浮层文本 |
| `OutdoorClassOnPreparingText` | string | `下节课程为户外课程，请合理规划时间，做好上课准备。` | 户外准备上课浮层文本 |
| `ClassOnPreparingMaskText` | string | `即将上课` | 准备上课遮罩文本 |
| `OutdoorClassOnPreparingMaskText` | string | `即将上课` | 户外准备上课遮罩文本 |
| `ClassOnMaskText` | string | `上课` | 上课遮罩文本 |
| `ClassOffMaskText` | string | `课间休息` | **下课遮罩文本** |
| `ClassOffOverlayText` | string | `""`（空串） | **下课浮层文本** |
| `IsSpeechEnabledOnClassPreparing` | bool | `true` | 准备上课是否语音 |
| `IsSpeechEnabledOnClassOn` | bool | `true` | 上课是否语音 |
| `IsSpeechEnabledOnClassOff` | bool | `true` | 下课是否语音（`GetNotificationMessage`/`BuildNotificationRequest` 读取后设 `NotificationContent.IsSpeechEnabled`） |
| `ShowTeacherName` | bool | false（ctor 未赋值） | 提醒中显示任课教师（`GetNotificationMessage` 读取） |

> 注意：`ClassNotificationProvider.GetEffectiveSettings()`（IL_0000–IL_0023）在“下一节课有 AttachedSettings 且启用”时**返回 attached settings**（`ClassNotificationAttachedSettings`），否则返回 provider 自身 `Settings`。即每节课可以在档案里覆盖这些文本/开关（这是 ClassIsland UI 的“按课程覆盖提醒”功能）。

### 4.3 `AfterSchoolNotificationProviderSettings`（放学提醒设置，主程序集）

**类型**：`public class ClassIsland.Models.NotificationProviderSettings.AfterSchoolNotificationProviderSettings : ObservableRecipient, IAfterSchoolNotificationProviderSettingsBase`。get/set 全 public。

| 属性 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| `IsEnabled` | bool | `true` | 是否启用放学提醒 |
| `NotificationMsg` | string | `今天的课程已结束，请同学们有序离开。` | 放学通知文本（`AfterSchoolNotificationProvider.OnAfterSchool` 使用） |

### 4.4 `NotificationSettings`（每个 provider / channel 的通用提醒设置，ClassIsland.Shared → 插件可直接引用）

**类型**：`public class ClassIsland.Shared.Models.Notification.NotificationSettings : ObservableRecipient, INotificationSettings`，属性全 public（`NotificationSettings::.ctor` IL 给默认值）：

| 属性 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| `IsNotificationEnabled` | bool | `true` | 该 provider/channel 的提醒开关 |
| `IsNotificationEffectEnabled` | bool | `true` | 特效 |
| `IsSpeechEnabled` | bool | false（未赋值） | 语音 |
| `IsNotificationSoundEnabled` | bool | false（未赋值） | 音效 |
| `NotificationSoundPath` | string | `""` | 音效文件 |
| `IsNotificationTopmostEnabled` | bool | false（未赋值） | 置顶 |
| `IsSettingsEnabled` | bool | false（未赋值） | 自定义设置开关（不在 `INotificationSettings` 接口里） |

存储位置（`Settings` 的属性，`ObservableDictionary<string, ...>`，key 为 GUID 字符串）：
- `NotificationProvidersEnableStates`：provider 总开关
- `NotificationProvidersNotifySettings`：provider 级 `NotificationSettings`
- `NotificationChannelsNotifySettings`：channel 级 `NotificationSettings`
- `NotificationProvidersPriority`：provider 排序
- `NotificationProvidersSettings`：provider 私有设置对象（object，运行时为强类型实例或 `JsonElement`）

`NotificationHostService` 的注册/查询 IL 证明这些键都用 `provider.ProviderGuid.ToString()`（IL_0044–IL_01D6）。

---

## 5. `INotificationHostService.GetNotificationProviderSettings<T>` / `WriteNotificationProviderSettings<T>`

**接口**：`public interface ClassIsland.Core.Abstractions.Services.INotificationHostService : IHostedService, INotifyPropertyChanged`（ClassIsland.Core）。DI 注册：`App.ConfigureServices` IL_0016 `AddSingleton<INotificationHostService, NotificationHostService>`；实现类 `ClassIsland.Services.NotificationHostService` 是 `public class`（主程序集）。

### 5.1 完整签名与可见性（Cecil 泛型 dump）

```csharp
public interface INotificationHostService : IHostedService, INotifyPropertyChanged
{
    // ... 其它成员见 §9（多数是 internal）
    public T GetNotificationProviderSettings<T>(Guid id) where T : class;   // public
    public void WriteNotificationProviderSettings<T>(Guid id, T settings);  // public，无泛型约束
    public void RegisterNotificationProvider(INotificationProvider provider); // public
    public void RegisterNotificationConsumer(INotificationConsumer consumer, int priority); // public
    public void UnregisterNotificationConsumer(INotificationConsumer consumer); // public
    public IList<NotificationPlayingTicket> PullNotificationRequests(); // public
    public bool IsNotificationsPlaying { get; } // public get only
}
```

出处：`ClassIsland.Core.dll` 接口 dump + generic constraint dump（`GetNotificationProviderSettings<1>(Guid id)` 带 `where T : class`；`WriteNotificationProviderSettings<1>(Guid id, T settings)` 无约束）。

### 5.2 行为（`NotificationHostService` IL 实证）

`GetNotificationProviderSettings<T>(Guid id)`（IL_0000–IL_00B0）：
1. 取 `Settings.NotificationProvidersSettings[id.ToString()]`；
2. 若值为 `null` → `Activator.CreateInstance<T>()`（**新默认实例**）；
3. 若值为 `JsonElement`（来自 `Settings.json` 反序列化）→ `JsonSerializer.Deserialize<JsonElement, T>(element, null)`；
4. 若值是 `T` → 直接返回；
5. **把结果写回字典**（`ObservableDictionary.set_Item`）再返回。

⇒ 陷阱：
- **`T` 必须与实际设置类型完全一致**，否则会静默得到 `Activator.CreateInstance<T>()` 的新实例（不是真实设置）。
- **不要用 `T = object`**：字典值为 null 时会创建 `new object()` 并缓存进字典，可能把 provider 设置写成空对象。
- 反序列化走的是 `JsonSerializer` 默认 options（`null`），设置类型只有 bool/int/string，无自定义 converter 问题（已核实 `ClassNotificationSettings`/`AfterSchoolNotificationProviderSettings` 属性只有这些）。
- 返回的是**和运行中 provider 共享的同一个实例**：`NotificationProviderBase<T>` 在构造时也调用 `GetNotificationProviderSettings<T>(ProviderGuid)` 并缓存为 `Settings`（`NotificationProviderBase<T>::.ctor(Boolean)` IL_000A–IL_0026；getter 直接返回缓存实例，IL_0000–IL_0010）。`NotificationHostService.RegisterNotificationProvider` 先建字典 key，之后 provider 构造时 Get 会把实例缓存进字典。⇒ **`Get` 出来的对象原地改属性，运行中的 provider 立刻能看到**（同一个对象）。

`WriteNotificationProviderSettings<T>(Guid id, T settings)`（IL_0000–IL_0042）：
- 只做 `Settings.NotificationProvidersSettings[id.ToString()] = settings`；
- **不调用 `SaveSettings`（不落盘）**；
- **不会替换/刷新运行中 provider 已经缓存的 `Settings` 实例**。所以：
  - 正确姿势：`var s = GetNotificationProviderSettings<T>(guid); s.XxxText = "...";`（原地改）→ 运行中生效；再 `Write` 一次（字典本来就指向同一对象，可省略但建议保留）→ 最后 `SettingsService.SaveSettings()` 落盘。
  - 错误姿势：`new ClassNotificationSettings { ... }` 然后 `Write` → 内存字典被替换，但**运行中 provider 仍用旧实例**，直到重启。（需实测：重启前 UI 设置页重新打开时可能触发 `SetupSettingsControl` 回写，不建议依赖。）

### 5.3 是否需要手动保存/刷新总结

| 操作 | 运行中生效 | 落盘 |
|---|---|---|
| `GetNotificationProviderSettings<T>` 后原地改属性 | ✅（同一实例） | ❌ 需 `SettingsService.SaveSettings()` |
| `WriteNotificationProviderSettings`（新对象） | ❌（provider 缓存旧实例） | ❌ 需 `SaveSettings()` |
| 直接改 `Settings.<属性>` | ✅ | ✅ 自动保存 |
| 就地改 `Settings.NotificationProvidersSettings/…` 字典 | ✅ | ❌ 需 `SaveSettings()` |
| 整体替换 `Settings.NotificationProvidersSettings = newDict` | ✅（host 每次取属性） | ✅（属性 set → 自动保存） |

### 5.4 示例：改“下课提醒”文本与开关（强类型，需引用主程序集）

```csharp
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;
using ClassIsland.Models.NotificationProviderSettings;
using ClassIsland.Services;

static readonly Guid ClassNotificationProviderGuid = new("08F0D9C3-C770-4093-A3D0-02F3D90C24BC");

var host = IAppHost.GetService<INotificationHostService>();
var settingsService = IAppHost.GetService<SettingsService>();

var s = host.GetNotificationProviderSettings<ClassNotificationSettings>(ClassNotificationProviderGuid);
s.ClassOffMaskText    = "下课";           // 下课遮罩
s.ClassOffOverlayText = "下课后请把作业交到讲台。"; // 下课浮层
s.IsSpeechEnabledOnClassOff = true;       // 下课语音
s.IsClassOffNotificationEnabled = true;   // 下课提醒开关
host.WriteNotificationProviderSettings(ClassNotificationProviderGuid, s); // 同一实例，确保字典一致
settingsService.SaveSettings("AIIsland Agent 修改下课提醒");              // 必须：Write 不落盘
```

> 并发/线程：这些对象会参与 Avalonia UI 绑定，建议在 UI 线程（`Dispatcher.UIThread`）执行；后台线程写入是否会抛跨线程异常“需实测”（本插件已有 `Infrastructure/UiThread.cs` 可复用）。

反射版（不引用主程序集）见 §9.2。

---

## 6. 课表编辑（ClassInfo / ClassPlan / Profile / TimeLayoutItem / SaveProfile）

全部模型在 `ClassIsland.Shared`（插件可直接编译引用）。

### 6.1 `ClassInfo`（`ClassIsland.Shared.Models.Profile.ClassInfo`，public class : AttachableSettingsObject）

| 成员 | 签名 | getter/setter 可见性 | 说明 |
|---|---|---|---|
| `Index` | `public int Index { get; set; }` | get public / **set public** | 节次下标（0-based），对应 `TimeLayout.Layouts` 中第 Index 个 TimeType==0 的时间点 |
| `SubjectId` | `public Guid SubjectId { get; set; }` | get public / **set public** | 科目 GUID；`Guid.Empty` 表示空课 |
| `IsEnabled` | `public bool IsEnabled { get; set; }` | get public / **set public** | 是否启用该节（默认 true，ctor IL_0016–IL_0018） |
| `IsChangedClass` | `public bool IsChangedClass { get; set; }` | get public / **set public** | 是否“临时换课”标记 |
| `IsEmpty` | `public bool IsEmpty { get; }` | get public / **set private** | **不可写**。只有静态 `ClassInfo.Empty`（`IsEmpty=true`）用 private setter 构造（`ClassInfo::.cctor` IL_0000–IL_0011），供 UI 表格占位；**业务上“空课”用 `SubjectId = Guid.Empty` 表示**（`ClassPlan.RefreshClassesList` IL_0106–IL_015E 判断 `SubjectId == Guid.Empty` 并尝试用 `TimeLayoutItem.DefaultClassId` 回填） |
| `CurrentTimeLayout` | `public TimeLayout CurrentTimeLayout { get; set; }` | get public / **set public** | 由 `RefreshClassesList` 自动设置（IL_00E1–IL_00F4）；手动 new ClassInfo 时需自己设 |
| `CurrentTimeLayoutItem` | `public TimeLayoutItem CurrentTimeLayoutItem { get; }` | get public / no setter | 由 `CurrentTimeLayout.Layouts[Index]` 查出（IL_0001–IL_0006 直接 `get_CurrentTimeLayout().get_Layouts()`）。ctor 默认 `CurrentTimeLayout = new TimeLayout()`（空表），因此“未接入真实 TimeLayout”时返回 `TimeLayoutItem.Empty`（静态单例）而不是真实时间点；只有把 `CurrentTimeLayout` 显式置 null 才会 NRE。手动 new ClassInfo 后想拿真实时间点，请先 set `CurrentTimeLayout = plan.TimeLayout` |
| `Empty` | `public static ClassInfo Empty { get; }` | public | 空单元格占位实例（单例，不要插进 `Classes` 后复用修改） |

构造函数：`public ClassInfo()`（`_subjectId = Guid.Empty`、`_currentTimeLayout = new TimeLayout()`、`_isEnabled = true`，IL_0000–IL_0023）。

### 6.2 `ClassPlan`（`ClassIsland.Shared.Models.Profile.ClassPlan`，public class : AttachableSettingsObject）

| 成员 | 签名 | 可见性 | 说明 |
|---|---|---|---|
| `Classes` | `public ObservableCollection<ClassInfo> Classes { get; set; }` | get/set public | 可直接改；ctor 会订阅 `Classes.CollectionChanged`（IL_0107–IL_0119）给新增/删除的 ClassInfo 挂 `PropertyChanged`；**整体替换** `Classes = new ObservableCollection(...)` 会走 `OnPropertyChanged("Classes")` 重新挂接（IL_00D2–IL_0178），但旧集合/旧对象上的订阅不会被移除（泄漏 + 旧对象变更仍会通知），**推荐就地增删/改现有对象** |
| `TimeLayout` | `public TimeLayout TimeLayout { get; }` | get public / no setter | 由内部字典 `TimeLayouts[TimeLayoutId]` 解析（IL_0000–IL_0011）；字典由 `Profile.RefreshTimeLayouts()` 注入（internal，但见 6.4 的自动调用） |
| `TimeLayoutId` | `public Guid TimeLayoutId { get; set; }` | get/set public | 指向 `Profile.TimeLayouts` 的 key |
| `TimeRule` | `public TimeRule TimeRule { get; set; }` | get/set public | 周次/星期规则（WeekDay/WeekCountDiv/WeekCountDivTotal） |
| `Name` / `IsEnabled` / `IsActivated` / `IsOverlay` / `OverlaySourceId` / `OverlaySetupTime` / `AssociatedGroup` | 见签名 | 全部 get/set public | `IsOverlay=true` 表示临时层 |
| `RefreshClassesList` | `internal void RefreshClassesList(bool isDiffMode = false)` | **internal**（不可调用） | 只在 `TimeLayout` 属性变更时由 `OnPropertyChanged` 调用；按 `TimeLayout.Layouts.Where(TimeType == 0)` 对齐 `Classes` 数量并重设 `Index/CurrentTimeLayout`（IL_00C5–IL_017B），并用 `DefaultClassId` 回填空课。**新造的 ClassPlan 必须自己填 Classes** |
| `RefreshIsChangedClass` / `NotifyClassesChanged` | internal/private | 不可调用 | 改 `IsChangedClass` 后 ClassIsland 会在 `ClassInfoOnPropertyChanged` 中自动 `RefreshIsChangedClass`（IL_0000–IL_0027，要求 plan `IsActivated` 或有条件） |

`ClassPlan` ctor 关键事实（IL_0000–IL_0130）：`_timeLayoutId = Guid.Empty`、`_classes = new ObservableCollection<ClassInfo>()`、`_name = "新课表"`、`_timeRule = new TimeRule()`、`_isEnabled = true`、`_associatedGroup = ClassPlanGroup.DefaultGroupGuid`、`_isValidTimeLayoutItemsDirty = true`；最后订阅自身 PropertyChanged/PropertyChanging、TimeLayout 相关事件与 `ClassesChanged`。

### 6.3 `Profile`（`ClassIsland.Shared.Models.Profile.Profile`，public class : ObservableRecipient）

| 成员 | 签名 | 可见性 |
|---|---|---|
| `Subjects` | `public ObservableDictionary<Guid, Subject> Subjects { get; set; }` | get/set public |
| `ClassPlans` | `public ObservableDictionary<Guid, ClassPlan> ClassPlans { get; set; }` | get/set public |
| `TimeLayouts` | `public ObservableDictionary<Guid, TimeLayout> TimeLayouts { get; set; }` | get/set public |
| `EditingSubjects` | `public ObservableCollection<Subject> EditingSubjects { get; set; }` | get/set public（`[JsonIgnore]`，由 `Subjects` 自动重建） |
| `OrderedSchedules` | `public ObservableDictionary<DateTime, OrderedSchedule> OrderedSchedules { get; set; }` | get/set public（按日期指定课表） |
| `SelectedClassPlanGroupId` / `TempClassPlanGroupId` / `IsTempClassPlanGroupEnabled` / `TempClassPlanGroupType` / `TempClassPlanGroupExpireTime` / `ClassPlanGroups` | — | get/set public |
| `Id` / `Name` / `OverlayClassPlanId` / `TempClassPlanId` / `IsOverlayClassPlanEnabled` 等 | — | get/set public |
| `RefreshTimeLayouts` | `internal void RefreshTimeLayouts()` | **internal**，会把 `profile.TimeLayouts`/`ClassPlans` 引用注入每个 ClassPlan（`Profile::RefreshTimeLayouts` IL_0000–IL_004D） |

**重要自动行为**：
- `Profile.set_ClassPlans` 与 `ClassPlans.CollectionChanged` 会自动调用 `RefreshTimeLayouts`（`Profile::set_ClassPlans` / `b__35_0` → `RefreshTimeLayouts` 的引用扫描；setter IL 内调用）。⇒ 通过 `profile.ClassPlans.Add(...)` 添加新 ClassPlan 时，`plan.TimeLayout` 会被自动接好（前提是 `TimeLayoutId` 指向已存在的 `Profile.TimeLayouts` key）。
- 添加科目：`profile.Subjects[guid] = new Subject { ... }` 触发 `SubjectsOnCollectionChanged` → `UpdateEditingSubjects` 重建 `EditingSubjects`（`Profile::SubjectsOnCollectionChanged` / `UpdateEditingSubjects` IL）。`EditingSubjectsOnCollectionChanged` 里对“往 EditingSubjects 添加项”的行为是**自动生成新 Guid 并加入 Subjects**（IL_007A–IL_00B3）——插件直接写 `Subjects` 更可控。
- `Profile` 没有自动持久化；所有修改要 `IProfileService.SaveProfile()`。

### 6.4 `Subject` / `TimeLayout` / `TimeLayoutItem`（public，ClassIsland.Shared）

`Subject`：`public string Name { get; set; }`、`Initial`、`TeacherName`、`bool IsOutDoor` 全部 get/set public；静态 `Fallback`/`Empty`/`Breaking`。

`TimeLayout`：`public ObservableCollection<TimeLayoutItem> Layouts { get; set; }`、`Name`、`IsOverlay`、`OverlaySourceId`、`IsActivated`、`IsActivatedManually` 全部 get/set public；public 方法 `InsertTimePoint(int index, TimeLayoutItem item)`、`RemoveTimePoint(TimeLayoutItem item)`。

`TimeLayoutItem`：**`public TimeSpan StartTime { get; set; }`、`public TimeSpan EndTime { get; set; }` getter/setter 均 public（可写）**；`TimeType`（int，0=上课段、1=课间段，`ClassPlan.RefreshClassesList` 谓词只取 `TimeType == 0`）、`BreakName`、`IsHideDefault`、`DefaultClassId`、`ActionSet` 均 get/set public。
- `[Obsolete("请使用 StartTime 属性。", true)] public string StartSecond` / `EndSecond`：**error: true，引用会编译失败 → 不可用**。
- 修改 `TimeLayoutItem` 属性会经 `TimeLayout` 的 `PropertyChanged` 通知（`TimeLayout::TimeLayoutItemOnPropertyChanged` IL_0000–IL_003A），并触发 `LayoutObjectChanged`；`TimeType` 变化还有专门处理。
- **注意**：`TimeLayout` 是按 `Profile.TimeLayouts` 共享的，改 `StartTime/EndTime` 会影响所有使用同一 TimeLayout 的课表（不是“只改今天”）。要只改某一天，用临时课表（§6.7）。

### 6.5 `IProfileService` / `IPublicProfileService.SaveProfile`

`public interface ClassIsland.Core.Abstractions.Services.IProfileService : IPublicProfileService`（Core）；`IPublicProfileService` 在 ClassIsland.Shared.IPC（插件可引用）。DI：`App.ConfigureServices` IL_0047 `AddSingleton<IProfileService, ProfileService>`。

`IPublicProfileService`（public 成员，摘自 IPC dump）：

```csharp
public interface IPublicProfileService
{
    public string CurrentProfilePath { get; set; }
    public Profile Profile { get; set; }
    public bool IsCurrentProfileTrusted { get; }
    public void SaveProfile();                 // 保存当前档案
    public void SaveProfile(string filename);  // 保存到 Profiles\<filename>
    public Guid? CreateTempClassPlan(Guid id, Guid? timeLayoutId, DateTime? enableDateTime);
    public Guid? CreateTempClassPlan(Guid id, Guid? timeLayoutId, DateTime? enableDateTime, bool createTempTimeLayout);
    public void ClearTempClassPlan();
    public void ConvertToStdClassPlan();
    public void ConvertToStdClassPlan(Guid id);
    public void SetupTempClassPlanGroup(Guid key, DateTime? expireTime);
    public void ClearTempClassPlanGroup();
}
```

`ProfileService.SaveProfile()` 行为（`ClassIsland.dll` IL）：
- 若 `_isProfileLoaded == false` → **直接 return（不保存）**（`SaveProfile()` IL_0000–IL_0008）；
- 否则 `SaveProfile(Path.GetFileName(CurrentProfilePath))`（IL_0009–IL_001A）；
- `SaveProfile(string filename)` → `ConfigureFileHelper.SaveConfig(Path.Combine(ProfilePath, filename), Profile)`（IL_0024–IL_003A），**同步写 JSON**；`ProfilePath = <AppRootFolder>\Profiles`（`ProfileService::.cctor` IL_003C–IL_004B），默认 `CurrentProfilePath = "Default.json"`（ctor IL_0001–IL_0006）。
- **不会**自动保存：ClassIsland 的档案编辑 UI 也是改完显式调用保存；插件修改 `Profile` 对象后必须自己调 `SaveProfile()`。
- 管理（Management）模式下档案可能被管理端覆盖/只读（`MergeManagementProfileAsync` 存在 + `IsCurrentProfileTrusted`）——**需实测**。

**是否需要额外刷新**：改 `ClassPlan.Classes` 后：
- 内存通知：`ClassInfo.PropertyChanged` → `ClassPlan.ClassInfoOnPropertyChanged` → `NotifyClassesChanged` → `ClassesChanged` 事件 + 绑定刷新（IL_0000–IL_0027）。
- 课程服务：`LessonsService.ProcessLessons()`（每个主计时器 tick 调用）通过 `CurrentClassPlan.Classes`、`GetClassIndex` 重新计算 `CurrentState/CurrentSubject/NextClassSubject/CurrentTimeLayoutItem`（`MainTimerOnTick` → `LoadCurrentClassPlan` IL_0007，`ProcessLessons` IL 中多处 `get_CurrentClassPlan`、`set_CurrentSubject` 等）。⇒ 改完后 **≤1 个 tick（约 1 秒）内生效**，不需要额外刷新 API。
- `LessonsService.CurrentClassPlanOnClassesChanged` 是空方法（IL_0000 `ret`）——不要指望它做刷新。

### 6.6 示例：改课表某一节（今天/某个课表）

```csharp
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;
using ClassIsland.Shared.Models.Profile;

var lessons = IAppHost.GetService<ILessonsService>();
var profileService = IAppHost.GetService<IProfileService>();

// 1) 取“今天”要执行的课表（详见 §7）
var plan = lessons.GetClassPlanByDate(DateTime.Today);   // ClassPlan
// 或 var plan = lessons.CurrentClassPlan;               // 当前加载的课表

// 2) 找到第 3 节（Index 从 0 开始；Classes 只包含 TimeType==0 的上课段）
var info = plan.Classes[2];
info.SubjectId = subjectGuid;      // Guid.Empty = 清空该节
info.IsChangedClass = true;        // 可选：标记“换课”
info.IsEnabled = true;

// 3) 持久化（改哪个课表对象都写回同一个 Profile 文件）
profileService.SaveProfile();
```

- `plan.Classes` 的下标与 `Index` 一致（`RefreshClassesList` 会把 `Classes[i].Index = i`，IL_00C5–IL_00DC）。
- 如果按“时间点”找而不是按下标：用 `plan.Classes.FirstOrDefault(c => c.CurrentTimeLayoutItem?.StartTime == target)`（注意 `CurrentTimeLayout` 为 null 时 `CurrentTimeLayoutItem` 会 NRE，加载后的档案不会为 null）。
- `SubjectId` 指向 `profile.Subjects`，查不到会显示空/回退（`Subject.Fallback`），不会抛异常（`LessonsService.CurrentSubjectHandler` 用 `Profile.Subjects` 查找，需实测具体回退）。

### 6.7 示例：新增科目

```csharp
var profileService = IAppHost.GetService<IProfileService>();
var profile = profileService.Profile;

var subjectId = Guid.NewGuid();
profile.Subjects[subjectId] = new Subject
{
    Name = "人工智能",
    Initial = "AI",
    TeacherName = "张老师",
    IsOutDoor = false
};
profileService.SaveProfile();   // 必须
```

### 6.8 示例：只改“明天”某节（临时课表 / 临时层）

`CreateTempClassPlan(id, timeLayoutId, enableDateTime)` 的 IL 实证：
- 若该日期已有 overlay 课表 → 返回 null；
- 取 `profile.ClassPlans[id]`，用 `DuplicateJson` **深拷贝**该 ClassPlan（IL_008A–IL_00C5），`enableDateTime` 为 null 时用“精确时间的当天”（`IAppHost.GetService<IExactTimeService>().GetCurrentLocalDateTime().Date`，IL_001F–IL_0047）；
- 设置 `IsOverlay=true`、`OverlaySourceId=原 plan id`、`Name = 原名 + "（临时层）"`、`OverlaySetupTime = 目标日期`（IL_0175–IL_01B7）；
- `Profile.IsOverlayClassPlanEnabled = true`；`Profile.OverlayClassPlanId = 新 Guid`；`Profile.ClassPlans.Add(新Guid, 临时plan)`；`Profile.OrderedSchedules[目标日期] = new OrderedSchedule { ClassPlanId = 新Guid }`（IL_01C3–IL_0215）；
- **不调用 `SaveProfile`**（需手动保存）。
- 临时 plan 是深拷贝，可以放心改它的 `Classes`（只影响那一天）。

```csharp
var profileService = IAppHost.GetService<IProfileService>();
var profile = profileService.Profile;
var tomorrow = DateTime.Today.AddDays(1);

var sourcePlanId = profile.ClassPlans.First(p => p.Value.Name == "周五课表").Key;
var tempPlanId = profileService.CreateTempClassPlan(sourcePlanId, null, tomorrow); // Guid?
if (tempPlanId is Guid id)
{
    var tempPlan = profile.ClassPlans[id];
    tempPlan.Classes[2].SubjectId = anotherSubjectGuid; // 只改“明天”的第 3 节
    profileService.SaveProfile();                       // 必须
}
// 撤销：profileService.ClearTempClassPlan();（注意：其 IL 只移除“今天”的 OrderedSchedules 项并清 OverlayClassPlanId，
//       对“明天”的临时课表清理是否正确 → 需实测；必要时手动 profile.OrderedSchedules.Remove(tomorrow) 后 SaveProfile）
```

其他相关 public API：`SetupTempClassPlanGroup(Guid key, DateTime? expireTime)`、`ClearTempClassPlanGroup()`、`ConvertToStdClassPlan()`、`CleanExpiredTempClassPlan()`、`ClearExpiredTempClassPlanGroup()`。

---

## 7. 按日期解析课表：`GetClassPlanByDate` / `GetCyclePositionsByDate`

`public interface ILessonsService : INotifyPropertyChanged, INotifyPropertyChanging, IPublicLessonsService`（Core）。DI：`AddSingleton<ILessonsService, LessonsService>`（`App.ConfigureServices` IL_007F）。⇒ 插件可 `IAppHost.GetService<ILessonsService>()`，得到的对象同时具备 `IPublicLessonsService` 的成员。

### 7.1 签名

```csharp
// ILessonsService（Core）public 方法
public void StartMainTimer();
public void StopMainTimer();
public ClassPlan GetClassPlanByDate(DateTime date, ref Guid? guid);                 // public
public ObservableCollection<int> GetCyclePositionsByDate(DateTime? referenceTime = null); // public

// 继承自 IPublicLessonsService（Shared.IPC）public 成员
public ClassPlan GetClassPlanByDate(DateTime date);   // public，内部调 (date, ref null)
public ClassPlan CurrentClassPlan { get; set; }
public bool IsClassPlanEnabled { get; }
public bool IsClassPlanLoaded { get; }
public int CurrentSelectedIndex { get; set; }
public Subject CurrentSubject { get; } ...
public TimeState CurrentState { get; }
public TimeLayoutItem CurrentTimeLayoutItem { get; }
public TimeLayoutItem NextClassTimeLayoutItem { get; }
public TimeLayoutItem NextBreakingTimeLayoutItem { get; }
public Subject NextClassSubject { get; }
public TimeSpan OnClassLeftTime { get; }
public TimeSpan OnBreakingTimeLeftTime { get; }
public bool IsTimerRunning { get; }
// 另有 internal：CurrentOverlayStatus 属性、DebugTriggerOnClass/OnBreakingTime/AfterSchool/StateChanged（插件不可用）
```

出处：`ClassIsland.Core.dll` `ILessonsService` 接口 dump；`ClassIsland.Shared.IPC.dll` `IPublicLessonsService` dump。

### 7.2 `GetClassPlanByDate(DateTime date, ref Guid? guid)` 语义（`LessonsService` IL 实证）

按顺序：

1. `guid = null`（IL_0014–IL_0015）。
2. **按日期指定（Override）**：`Profile.OrderedSchedules.TryGetValue(date.Date)` 命中，且其 `ClassPlanId` 存在 `Profile.ClassPlans`，且（不是 overlay 或 `Profile.IsOverlayClassPlanEnabled`）→ `guid = 该 plan id`，返回该 plan（IL_001B–IL_007B）。← 临时课表/按日期改课表都走这里。
3. **临时课表（全局）**：`Profile.TempClassPlanId` 有值、plan 存在、`Profile.TempClassPlanSetupTime.Date >= date.Date` → `guid = TempClassPlanId`，返回（IL_007C–IL_0102）。
4. **筛选**（IL_0103–IL_0189）：
   - `Where`：`plan.AssociatedGroup` 属于 `{GlobalGroupGuid, Profile.SelectedClassPlanGroupId, TempClassPlanGroupId（启用且未过期时）}`（谓词 `b__0` IL_0000–IL_00ED）；
   - `OrderByDescending`：分组优先级 3=临时分组、2=当前选中分组、1=全局分组、0=其它（谓词 `b__1` IL_0000–IL_0067）；
   - `Where(CheckClassPlan(plan, date))`（谓词 `b__2` 调 `LessonsService.CheckClassPlan`）；`FirstOrDefault`；`guid = 选中 plan 的 key`。

`CheckClassPlan(ClassPlan plan, DateTime date)`（private，IL_0000–IL_00DB）规则：
- `plan.IsOverlay == true` → false；`plan.IsEnabled == false` → false；
- `plan.TimeRule.WeekDay != (int)date.DayOfWeek` → false（注：`TimeRule.WeekDay` 是 int，与 `DayOfWeek` 比较）；
- `plan.AssociatedGroup` 必须是全局组 / 当前选中组 / 临时组；
- `plan.TimeRule.WeekCountDivTotal > Settings.MultiWeekRotationMaxCycle` → false；
- `plan.TimeRule.WeekCountDiv == 0` → true（每周都上）；
- 否则：`GetCyclePositionsByDate(date)[plan.TimeRule.WeekCountDivTotal] == plan.TimeRule.WeekCountDiv`。

⇒ 结论：对**任意日期**（含明天）调 `GetClassPlanByDate` 都能得到“该日期按规则应执行的课表”；`ref Guid?` 用于拿回课表 id（区分临时/按日期覆盖的情况）。**要“今天/明天”的 ClassPlan 直接用这个方法，不要自己解析 TimeRule。**

### 7.3 `GetCyclePositionsByDate(DateTime? referenceTime = null)` 语义（IL 实证）

- `referenceTime == null` → 用 `IExactTimeService.GetCurrentLocalDateTime()`（IL_0000–IL_0025，传入 null 时取精确当前时间；**注意该方法 IL 里有对参数赋值的模式，传 null 是官方支持的用法**）。
- 返回 `ObservableCollection<int>`：先放两个 `-1`（下标 0、1），然后对 `周期 n = 2 .. Settings.MultiWeekRotationMaxCycle`，计算：
  `weekIndex = floor((referenceTime.Date - Settings.SingleWeekStartTime.Date).TotalDays / 7)`；
  `v = (weekIndex + Settings.MultiWeekRotationOffset[n]（越界取 0）) % n`；`v < 0 → v += n`；`Add(v + 1)`。
- ⇒ **返回值的下标 = 周期总数（WeekCountDivTotal），值 = 该周期下的 1-based 周次**（0/1 号元素是 -1 占位）。`CheckClassPlan` 正是用 `[WeekCountDivTotal]` 取周次与 `TimeRule.WeekCountDiv` 比较。

### 7.4 示例：今天 / 明天的课表

```csharp
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;

var lessons = IAppHost.GetService<ILessonsService>();

// 今天
Guid? todayId = null;
var todayPlan = lessons.GetClassPlanByDate(DateTime.Today, ref todayId);

// 明天
Guid? tomorrowId = null;
var tomorrowPlan = lessons.GetClassPlanByDate(DateTime.Today.AddDays(1), ref tomorrowId);

// 本周循环位置（下标 2..MultiWeekRotationMaxCycle 才有意义）
var positions = lessons.GetCyclePositionsByDate(null);
// positions[3] == 三周循环下的当前周次（1..3），positions[0]/[1] == -1
```

也可用单参数重载：`lessons.GetClassPlanByDate(date)`（拿不到 plan id）。当前实际执行的课表用 `lessons.CurrentClassPlan`（`IsClassPlanLoaded` 判断是否已加载）。

---

## 8. 插件注册 Hosted Service / 定时任务

### 8.1 `AddHostedService` 可用（证据充分）

- `PluginBase.Initialize(HostBuilderContext context, IServiceCollection services)` 接收的就是**主机构建器的 `IServiceCollection`**：`PluginService.InitializePlugins` IL_0401–IL_0403 直接调用 `PluginBase::Initialize(HostBuilderContext, IServiceCollection)`，并随后把插件实例 `AddSingleton(Type, object)` 加进同一容器（IL_0408–IL_0425）。
- ClassIsland 自己就用 `AddHostedService`：`App.ConfigureServices` IL_008D `AddHostedService<MemoryWatchDogService>`；`NotificationProviderRegistryExtensions.AddNotificationProvider<T>` 内部也是 `AddHostedService<TNotificationProvider>`（Core IL_0013–IL_0018 / IL_001C–IL_0021）。
- `IHost` 在插件注册之后才 `Build()` 并 `StartAsync()`（`App` IL_086B `Build()`、IL_0870 `IAppHost.Host = host`、IL_1236 `IHost.StartAsync`）。
- 当前 `AIIsland.Agent.csproj` 已引用 `Microsoft.Extensions.Hosting.Abstractions`，`AddHostedService<T>` 扩展方法可用。

⇒ 插件里可以：

```csharp
public override void Initialize(HostBuilderContext context, IServiceCollection services)
{
    ...
    services.AddHostedService<AgentScheduler>();   // AgentScheduler : IHostedService
}

public sealed class AgentScheduler : IHostedService
{
    private CancellationTokenSource _cts;
    private Task _loop;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loop = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            while (await timer.WaitForNextTickAsync(_cts.Token)) { /* 定时任务 */ }
        });
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _cts?.Cancel();
        if (_loop is not null) { try { await _loop; } catch { } }
    }
}
```

注意：
- hosted service 的 `StartAsync` 在 `IAppHost.Host` 赋值之后由 `IHost.StartAsync` 调用 ⇒ 在该方法里可以 `IAppHost.GetService<ILessonsService>()`；**不要在 `Plugin.Initialize` 里解析 ClassIsland 服务**（Host 为 null）。
- 若定时任务要碰 UI（Avalonia 控件/设置对象绑定），需回到 UI 线程（`Dispatcher.UIThread`；本仓库已有 `Infrastructure/UiThread.cs`）。

### 8.2 `IAutomationService` 不适合承载“插件自己的定时任务”

`public interface ClassIsland.Core.Abstractions.Services.IAutomationService`（Core）全部内容：

```csharp
public static List<TriggerInfo> RegisteredTriggers { get; }
public ObservableCollection<Workflow> Workflows { get; set; }
public IReadOnlyList<string> Configs { get; set; }
public void SaveConfig(string note = null);   // 保存自动化配置文件
public void RefreshConfigs();                 // 重新加载配置文件列表
```

实现类 `public class ClassIsland.Services.AutomationService : ObservableRecipient, IAutomationService`（主程序集）：
- **不是 `IHostedService`**；通过 `LessonsService.PostMainTimerTicked` 驱动（`LessonsServiceOnPostMainTimerTicked`），定时能力来自“自动化配置里的 Trigger（如 CronTrigger）”而非公开 API。
- 私有方法 `LoadConfig/UnloadWorkflow/LoadTrigger/ActivateTrigger` 都是 private；插件只能通过 `Workflows` 集合 + `SaveConfig` 间接影响，且要用户级自动化配置文件配合，**没有“注册一个周期回调”的入口**。

⇒ 结论：**插件自己的定时任务用 `AddHostedService` + `PeriodicTimer`（或 `System.Threading.Timer`/`Task.Delay` 循环）实现**；`IAutomationService` 只适合“与 ClassIsland 的自动化系统集成”（注册 Trigger 类型需 `services.AddTrigger<T>()`，触发/动作由用户在自动化配置里编排，成本高、语义不匹配）。

---

## 9. 不可用 / 需要反射 的 API 清单

### 9.1 需要引用主程序集（`ClassIsland.dll`）才能强类型使用（否则必须反射）

| 类型/成员 | 位置 | 说明 |
|---|---|---|
| `ClassIsland.Services.SettingsService`（含 `Settings`、`SaveSettings`、`LoadSettingsAsync`、`AddSettingsOverlay` 等） | ClassIsland.dll | 非插件 API 程序集；`AddSingleton<SettingsService>` 具体类型注册，`IAppHost.TryGetService<SettingsService>()` 可拿到（前提是能引用该类型） |
| `ClassIsland.Models.Settings` | ClassIsland.dll | 同上 |
| `ClassIsland.Models.NotificationProviderSettings.ClassNotificationSettings` / `AfterSchoolNotificationProviderSettings` | ClassIsland.dll | `GetNotificationProviderSettings<T>` 的 `T` |
| `ClassIsland.Models.IClassNotificationSettings` / `ClassIsland.Services.NotificationProviders.ClassNotificationProvider` / `AfterSchoolNotificationProvider` | ClassIsland.dll | 一般不需要直接用（GUID + §5 API 即可） |
| `ClassIsland.Models.AttachedSettings.ClassNotificationAttachedSettings` | ClassIsland.dll | 按课程覆盖提醒（如需修改“每节课的提醒覆盖”） |

**反射写法（不引用主程序集）**：

```csharp
using System.Reflection;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;

// 1) SettingsService
var asm = Assembly.Load("ClassIsland");
var svcType = asm.GetType("ClassIsland.Services.SettingsService", true);
var svc = IAppHost.Host.Services.GetService(svcType);
var settings = svcType.GetProperty("Settings").GetValue(svc);
settings.GetType().GetProperty("Opacity").SetValue(settings, 0.8); // 触发自动保存

// 2) 提醒提供方设置（以 ClassNotificationSettings 为例）
static readonly Guid ClassNotifyGuid = new("08F0D9C3-C770-4093-A3D0-02F3D90C24BC");
var host = IAppHost.GetService<INotificationHostService>();
var settingsType = asm.GetType("ClassIsland.Models.NotificationProviderSettings.ClassNotificationSettings", true);

var getMi = typeof(INotificationHostService).GetMethod("GetNotificationProviderSettings")!
    .MakeGenericMethod(settingsType);
var providerSettings = getMi.Invoke(host, new object[] { ClassNotifyGuid })!;

settingsType.GetProperty("ClassOffMaskText")!.SetValue(providerSettings, "下课");
settingsType.GetProperty("ClassOffOverlayText")!.SetValue(providerSettings, "请交作业");

var writeMi = typeof(INotificationHostService).GetMethod("WriteNotificationProviderSettings")!
    .MakeGenericMethod(settingsType);
writeMi.Invoke(host, new object[] { ClassNotifyGuid, providerSettings });

// 3) 落盘
svcType.GetMethod("SaveSettings")!.Invoke(svc, new object[] { "AIIsland Agent" });
```

### 9.2 internal 成员（即使引用主程序集/在 Core 里也不可调用）

| 类型 | 成员 | 可见性 | 替代/说明 |
|---|---|---|---|
| `INotificationHostService` | `RequestQueue`、`NotificationProviders`、`CurrentRequest`、`GetRequest()` | internal | 插件看不到 provider 列表/队列；如需自己发提醒，用 **自建 provider**（`NotificationProviderBase.ShowNotification` 是 **public**，见下） |
| `INotificationHostService` | `ShowNotification` / `ShowNotificationAsync` / `ShowChainedNotifications` / `ShowChainedNotificationsAsync` / `RegisterNotificationChannel` / `CancelAllNotifications` | **internal** | **插件不能通过这些直接弹提醒**。替代：继承 `NotificationProviderBase`（Core public abstract）并调用其 **public** `ShowNotification(NotificationRequest)` / `ShowNotificationAsync` / `ShowChainedNotifications`（Core dump 证实 public）——本插件现有 `AgentNotificationProvider` 即此模式 |
| `ILessonsService` | `CurrentOverlayStatus` 属性（get/set） | internal | 只读状态请用 `CurrentState`（public） |
| `ILessonsService` | `DebugTriggerOnClass/OnBreakingTime/OnAfterSchool/OnStateChanged` | internal | 不能用；测试提醒请直接用自建 provider 发通知 |
| `IProfileService` | `LoadProfileAsync()` | 接口上 internal（实现类 `ProfileService.LoadProfileAsync` 是 public） | 一般不需要手动加载 |
| `ClassInfo` | `IsEmpty` setter | **private** | 不可写；空课用 `SubjectId = Guid.Empty`；`ClassInfo.Empty` 静态单例供 UI 占位 |
| `ClassPlan` | `RefreshClassesList(bool)`、`RefreshIsChangedClass()`、`TimeLayouts`/`ClassPlans` 属性 setter | internal | 新造 ClassPlan 时自己填 `Classes`（`Index`、`CurrentTimeLayout`）；添加进 `Profile.ClassPlans` 会自动接好 `TimeLayouts` |
| `Profile` | `RefreshTimeLayouts()` | internal | 由 `Profile.ClassPlans` 的 setter/CollectionChanged 自动触发，通常不用手动 |
| `NotificationProviderInfo` | `ProviderType` / `SettingsType` / `HasSettings` setter；`NotificationChannelInfo.AssociatedProviderGuid` setter | internal | 注册时由 `NotificationProviderRegistryExtensions.Register` 写入，插件只读 |
| `NotificationProviderBase` | `SettingsInternal`、`__NotificationHostService`、`Info`、`Channels` | internal/private | 子类通过 `NotificationProviderBase<T>.Settings`（public）访问设置 |
| `SettingsService` | `SkipMigration`、`SettingsChanged` | private | — |
| `TimeLayoutItem` | `StartSecond` / `EndSecond` | `[Obsolete(..., true)]` | **编译错误**，用 `StartTime`/`EndTime` |
| `Settings` | 部分 `[JsonIgnore]` 属性（`SentryEnabled`、`SelectedPlatte`、`DebugTimeSpeed`、`DebugTimeOffsetSeconds` 等） | set 后不自动保存 | 需要时手动 `SaveSettings()` |

### 9.3 其它限制

- 插件不能拿到 `NotificationHostService` / `LessonsService` / `ProfileService` 的**具体类型实例**（DI 只注册了接口：`AddSingleton<INotificationHostService, NotificationHostService>` 等）；只有 `SettingsService` 以具体类型注册。要具体类型只能 `IAppHost.Host.Services.GetService(typeof(...))`（引用主程序集时）。
- `INotificationHostService.GetNotificationProviderSettings<T>` 的 `T` 若传 `object`：字典值为 `null` 时会 `Activator.CreateInstance<object>()` 并缓存空对象（可能污染 provider 设置）→ **禁止**；必须传真实设置类型。
- `NotificationProviderInfo.Guid` 是 `Guid`（attribute 构造参数字符串由 `Guid.Parse` 转），`Settings.NotificationProvidersSettings` 的 key 是 `Guid.ToString()`（默认小写连字符）→ 自己造 key 时用 `guid.ToString()` 保持一致。

---

## 10. 未决 / 需实测清单

1. **主程序集引用方案的长期稳定性**：本报告用 IL 证明 `PluginLoadContext.Load` 回落默认 ALC（运行时能找到 `ClassIsland.dll`），但没有实机加载测试；ClassIsland 升级后版本号变化可能需要重新编译（`Private=false` 引用不打包）。
2. **后台线程写 Settings / 提醒设置**是否触发 Avalonia 跨线程异常：建议统一 `Dispatcher.UIThread` 执行（本仓库 `UiThread.cs`）。
3. `Settings.IsClassPrepareNotificationEnabled` / `IsClassChangingNotificationEnabled` / `IsClassOffNotificationEnabled` / `ClassPrepareNotifySeconds` 已确认无 IL 读取点；但可能被 XAML 反射绑定到设置页控件——修改后是否影响设置页显示、是否完全无用，需实测。
4. **放学提醒的触发时机**：`AfterSchoolNotificationProvider.OnAfterSchool` 由 `LessonsService.OnAfterSchool` 事件触发；事件触发条件在 `LessonsService.ProcessLessons` 内（当天课程全部结束）。若要用 AI 生成“放学前 X 分钟”的提醒，用自建 provider + 自建计时器更可控。
5. `CreateTempClassPlan` 对“明天”的清理：`ClearTempClassPlan()` 只移除**今天**的 `OrderedSchedules` 项（IL_0074–IL_00AC），对“明天”的临时课表清理/恢复是否正确需实测；保守做法是调用后自行 `profile.OrderedSchedules.Remove(目标日期)` + `SaveProfile()`。
6. 管理（Management）模式/未信任档案下 `SaveProfile` 是否被拦截：`SaveProfile` IL 本身没有检查，但管理端可能覆盖档案，需实测。
7. `GetNotificationProviderSettings<T>` 在“provider 尚未构造”（很早期）时的行为：会创建并缓存默认实例；插件一般在运行期调用，问题不大，但若在 `Plugin.Initialize`/host 启动早期调用可能拿到未注册的 key（`ObservableDictionary` indexer 对不存在 key 可能抛异常——`set_Item` 是赋值，getter 在 `Get` IL 里直接 `get_Item`）。结论：**只在 `StartAsync` 之后调用**。

---

## 附录 A：关键 GUID 速查

```csharp
// 提醒提供方
public static readonly Guid ClassNotificationProviderGuid =
    new("08F0D9C3-C770-4093-A3D0-02F3D90C24BC"); // 上下课提醒
public static readonly Guid AfterSchoolNotificationProviderGuid =
    new("8FBC3A26-6D20-44DD-B895-B9411E3DDC51"); // 放学提醒

// 上下课提醒的频道（channel）
public static readonly Guid ClassPreparingChannelGuid =
    new("CDDFE7FF-B904-4C73-B458-82793B2F66E9"); // 准备上课
public static readonly Guid ClassOnChannelGuid =
    new("AFF5B9A4-037C-4A71-8563-C9EA87DDA75C"); // 上课
public static readonly Guid ClassOffChannelGuid =
    new("77C9F3FB-0A2A-4B22-BDDF-3C333462B2F9"); // 下课
```

## 附录 B：数据/文件位置

| 内容 | 路径 | 出处 |
|---|---|---|
| 应用设置 | `<AppRootFolder>\Settings.json` | `SettingsService.LoadSettingsAsync`/`SaveSettings` IL 的 `CommonDirectories.AppRootFolderPath` + `"Settings.json"` |
| 档案文件 | `<AppRootFolder>\Profiles\<CurrentProfilePath 文件名>`（默认 `Default.json`） | `ProfileService::.cctor` IL_003C–IL_004B；`SaveProfile` IL |
| 自动化配置 | `AutomationService.AutomationConfigsFolderPath`（public static string） | `AutomationService` rich dump |
| 插件配置 | `<AppRootFolder>\PluginConfigs\<plugin id>`（`PluginConfigFolder`） | `PluginService.InitializePlugins` IL_03C3–IL_03F5 |

## 附录 C：调研方法 / 复现命令

```powershell
$asmDir = '<ClassIsland 安装目录>'   # 例如 C:\Program Files\ClassIsland\app-2.1.0.1-0
# 类型/成员/可见性
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\dump8.ps1 -AsmPath "$asmDir\ClassIsland.dll" -TypeName "ClassIsland.Services.NotificationProviders.ClassNotificationProvider"
# 构造参数/默认值
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\dump3.ps1 -AsmPath "$asmDir\ClassIsland.dll" -TypeName "ClassIsland.Services.SettingsService" -MemberName "SaveSettings"
# 泛型签名/约束、属性 getter/setter 可见性、自定义特性实参、默认值、IL 调用点
#   → 本报告使用了临时目录里的 Cecil 脚本（cecil-rich.ps1 / cecil-generic.ps1 / cecil-il.ps1 / cecil-scan.ps1 / cecil-refs.ps1），
#     与上述反编译脚本同源（Mono.Cecil 读取 + 反射式 dump），未写入仓库。
```

> 注：主程序集 `ClassIsland.dll` 没有随附 XML 文档（目录里只有 `ClassIsland.Core.xml` / `ClassIsland.Shared.xml` / `ClassIsland.Shared.IPC.xml` 等），因此 Settings/提醒设置的中文含义来自 IL 使用点 + `[SettingsInfo]` 特性的中文显示名，而非 XML 注释。

## 附录 D：CASL 用到的自动化 API 结论

在实现 CASL（1.11.0.0）时进一步验证了以下调用方式，供后续扩展参考：

```csharp
// 1. 注册自定义行动（不需要设置 UI 控件，也不进入行动菜单）
services.AddAction<CaslRunAction>(); // [ActionInfo(id, name, icon, false, "")]

// 2. 执行任意已注册行动
var item = new ActionItem { Id = actionId, Settings = JsonSerializer.SerializeToElement(settings) };
var action = ActionBase.GetInstance(item); // 会把 JsonElement 反序列化成设置类型，并迁移 classisland.settings.* 伪行动
var actionSet = new ActionSet { Name = "CASL", IsEnabled = true, IsRevertEnabled = false };
actionSet.ActionItems.Add(item);
await actionService.InvokeActionSetAsync(actionSet, isRevertable: false);
if (!string.IsNullOrWhiteSpace(item.Exception)) { /* 行动失败 */ }

// 3. 判断一条注册规则
var rule = new Rule { Id = ruleId, Settings = settingsObject };
var ruleset = new Ruleset
{
    Mode = RulesetLogicalMode.And,
    Groups = { new RuleGroup { Rules = { rule } } }
};
var satisfied = rulesetService.IsRulesetSatisfied(ruleset);

// 4. 修改当前自动化配置（工作流集合）后必须保存
var workflow = new Workflow { IsConditionEnabled = false, ActionSet = actionSet };
workflow.Triggers.Add(new TriggerSettings { Id = triggerInfo.Id, Settings = triggerSettingsObject });
automationService.Workflows.Add(workflow);
automationService.SaveConfig("CASL task");
```

要点：

- `ActionBase.GetInstance` 会读取 `ActionItem.Settings`；对 `classisland.settings.*` 这类旧伪行动会先调用行动服务的迁移逻辑，再按 `IActionService.ActionInfos` 解析。
- `IActionService.InvokeActionSetAsync` 会把行动异常写入 `ActionItem.Exception` 而不是向调用方抛出，CASL 宿主据此判断失败。
- 规则设置类型来自 `IRulesetService.Rules[id].SettingsType`，可用 `JsonSerializer` 反序列化后构造 `Rule`；用 `IRulesetService.IsRulesetSatisfied` 评估，与 ClassIsland 行动/触发器实际判定一致。
- `IAutomationService.Workflows` 是当前配置的工作流集合；修改后调用 `SaveConfig` 才会落盘。`Settings.IsAutomationEnabled` 是自动化总开关，新增 `cron` / `trigger_id` 工作流时应先检查。
- `IAutomationService.RegisteredTriggers` 提供触发器 id、名称与设置类型；ExtraIsland 等插件触发器也在这里，`trigger_settings` 需按对应设置类型反序列化。
- ClassIsland 的自动化工作流 JSON 中行动集合字段名是 `Actions`（不是 `ActionItems`），但运行时模型 `ActionSet.ActionItems` 才是代码侧使用的集合；直接改 JSON 文件时必须写 `Actions` 并保持 `Guid`、`Triggers` 等结构。
