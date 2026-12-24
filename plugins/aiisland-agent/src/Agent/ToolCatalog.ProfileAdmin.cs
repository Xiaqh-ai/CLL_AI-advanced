using System.Globalization;
using System.Reflection;
using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Services;
using ClassIsland.Shared;
using ClassIsland.Shared.Helpers;
using ClassIsland.Shared.Models.Automation;
using ClassIsland.Shared.Models.Profile;

namespace AIIsland.Agent.Agent;

/// <summary>
/// 档案管理员工具：查看/新建/重命名/删除 Profiles 下的档案，并编辑时间表、课表、科目、
/// 课表群与预定课表。当前档案走 ClassIsland 内存对象 + SaveProfile，其它档案读写文件。
/// </summary>
public sealed partial class ToolCatalog
{
    private sealed class ProfileEditContext
    {
        public ProfileService Service { get; init; }

        public Profile Profile { get; init; }

        public string FileName { get; init; }

        public string FilePath { get; init; }

        public bool IsCurrent { get; init; }
    }

    private sealed class ProfileClassSnapshot
    {
        public Guid SubjectId { get; init; }

        public bool IsEnabled { get; init; }

        public bool IsChangedClass { get; init; }
    }

    private static void AddProfileAdminTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "get_profile",
            "读取一份档案的完整摘要：Id、名称、课表群、时间表、课表、科目与预定课表。profile 省略表示当前档案；可传文件名或名称。编辑前先用它了解结构。",
            "{\"profile\":\"Default.json\"}",
            false,
            GetProfileAdminAsync));

        tools.Add(new AgentTool(
            "list_time_layouts",
            "列出指定档案的全部时间表（含 id、名称、时间点数量、上课节数、被哪些课表使用）。profile 省略表示当前档案。",
            "{\"profile\":\"Default.json\"}",
            false,
            ListTimeLayoutsAdminAsync));

        tools.Add(new AgentTool(
            "get_time_layout",
            "查看一个时间表的全部时间点：start/end、type（0 上课、1 课间、2 分割线、3 行动）、hidden、默认科目、课间名与行动组。layout 可为名称或 id。",
            "{\"profile\":\"Default.json\",\"layout\":\"日常时间\"}",
            false,
            GetTimeLayoutAdminAsync));

        tools.Add(new AgentTool(
            "get_class_plan",
            "查看一张课表的完整信息：时间表、TimeRule（week_day/多周轮换）、课表群、启停、各节科目与时间段。plan 可为名称或 id。",
            "{\"profile\":\"Default.json\",\"plan\":\"周一\"}",
            false,
            GetClassPlanAdminAsync));

        tools.Add(new AgentTool(
            "create_profile",
            "新建档案文件（自动补 .json）。传 copy_from 时复制该档案（保留 Id 和全部内容）；不传则创建空白档案，带当前档案的科目和课表群。不会自动切换当前档案。",
            "{\"name\":\"新档案\",\"copy_from\":\"Default.json\"}",
            true,
            CreateProfileAdminAsync));

        tools.Add(new AgentTool(
            "update_profile",
            "修改档案的显示名称（Profile.Name）或当前选中的课表群；不改变文件名，也不切换当前档案。selected_group 可传群名或群 id。",
            "{\"profile\":\"Default.json\",\"name\":\"我的档案\",\"selected_group\":\"默认\"}",
            true,
            UpdateProfileAdminAsync));

        tools.Add(new AgentTool(
            "rename_profile",
            "重命名档案文件；若重命名的是当前档案，会同步 ClassIsland 的当前档案设置。目标文件已存在或名称非法时失败。",
            "{\"name\":\"旧档案\",\"new_name\":\"新档案\"}",
            true,
            RenameProfileAdminAsync));

        tools.Add(new AgentTool(
            "delete_profile",
            "永久删除一份档案文件及同名 .bak。必须 confirm:true；禁止删除当前档案。",
            "{\"name\":\"旧档案\",\"confirm\":true}",
            true,
            DeleteProfileAdminAsync));

        tools.Add(new AgentTool(
            "create_time_layout",
            "新建时间表。items 可选，按数组顺序作为时间点；每项含 start/end（HH:mm 或 HH:mm:ss）、type（0 上课、1 课间、2 分割线、3 行动，也接受 class/break/split/action 或中文）、可选 hidden、default_subject（科目名或 id）、break_name、action_set（仅 type=3 的原样 JSON）。",
            "{\"profile\":\"\",\"name\":\"新时间表\",\"items\":[{\"start\":\"07:30\",\"end\":\"08:10\",\"type\":0},{\"start\":\"08:10\",\"end\":\"08:20\",\"type\":1}]}",
            true,
            CreateTimeLayoutAdminAsync));

        tools.Add(new AgentTool(
            "update_time_layout",
            "重命名或整体替换时间表的时间点（items 给定时必须包含全部时间点，省略等于删除）。替换会同步所有使用该时间表的课表节数，并按节次保留原科目/启用/换课状态。不含 items 时只改名。",
            "{\"profile\":\"\",\"layout\":\"新时间表\",\"new_name\":\"作息表\",\"items\":[{\"start\":\"07:30\",\"end\":\"08:10\",\"type\":0}]}",
            true,
            UpdateTimeLayoutAdminAsync));

        tools.Add(new AgentTool(
            "delete_time_layout",
            "删除未被任何课表引用的时间表。必须 confirm:true；被引用时拒绝并列出课表。",
            "{\"profile\":\"\",\"layout\":\"新时间表\",\"confirm\":true}",
            true,
            DeleteTimeLayoutAdminAsync));

        tools.Add(new AgentTool(
            "create_class_plan",
            "新建课表。必填 name、time_layout、week_day（0–6 或 周日..周六 / sun..sat；0=周日、1=周一）。classes 可选：长度必须等于时间表上课节数（TimeType==0），元素为科目名/id，空字符串/null/空/空课/无 表示空课。week_count_div/week_count_div_total 可选（默认 0/2），group 可选，enabled 默认 true。",
            "{\"profile\":\"\",\"name\":\"新课表\",\"time_layout\":\"日常时间\",\"week_day\":\"周一\"}",
            true,
            CreateClassPlanAdminAsync));

        tools.Add(new AgentTool(
            "create_weekly_timetable",
            "【根据图片/整张表格新建整套课表时优先用这个】一次新建：一个新时间表 + 每个上课日一张课表 + 自动补建缺少的科目。layout_name 为新时间表名（不能与已有时间表重名）；items 是全天时间点数组，按开始时间升序，type=0 是上课节次、type=1 是课间（大课间、午休也用 type=1，可带 break_name），相邻时段之间不要留空档；days 每个有课的日子一项：week_day（周一..周日或1..6、0）、name（该天课表名，不能与已有课表重名，省略默认“周X课表”）、classes（按 items 中 type=0 的先后顺序逐节给科目名，长度必须等于 type=0 的数量，空课给空字符串）。create_missing_subjects 默认 true：classes 中档案里没有的科目会自动新建，已有同名科目直接复用；false 时缺科目会报错（可先 create_subject）。成功后用 get_profile 核对。",
            "{\"profile\":\"\",\"layout_name\":\"2026新作息时间表\",\"items\":[{\"start\":\"08:00\",\"end\":\"08:40\",\"type\":0},{\"start\":\"08:40\",\"end\":\"08:50\",\"type\":1,\"break_name\":\"课间\"},{\"start\":\"08:50\",\"end\":\"09:30\",\"type\":0},{\"start\":\"09:30\",\"end\":\"10:00\",\"type\":1,\"break_name\":\"大课间\"},{\"start\":\"10:00\",\"end\":\"10:40\",\"type\":0}],\"days\":[{\"week_day\":\"周一\",\"name\":\"周一课表\",\"classes\":[\"语文\",\"数学\",\"英语\"]},{\"week_day\":\"周二\",\"name\":\"周二课表\",\"classes\":[\"数学\",\"英语\",\"美术\"]}],\"create_missing_subjects\":true}",
            true,
            CreateWeeklyTimetableAdminAsync));

        tools.Add(new AgentTool(
            "update_class_plan",
            "修改课表的名称、时间表、week_day/多周轮换、课表群、启停或整表科目（classes）。classes 给定时长度必须等于目标时间表上课节数；改时间表但不给 classes 时按节次保留原科目。",
            "{\"profile\":\"\",\"plan\":\"新课表\",\"week_day\":1,\"enabled\":false}",
            true,
            UpdateClassPlanAdminAsync));

        tools.Add(new AgentTool(
            "delete_class_plan",
            "删除课表。必须 confirm:true；会拒绝删除当前正在使用、临时层/overlay、被预定课表或其它课表 OverlaySourceId 引用的课表，并返回引用信息。",
            "{\"profile\":\"\",\"plan\":\"新课表\",\"confirm\":true}",
            true,
            DeleteClassPlanAdminAsync));

        tools.Add(new AgentTool(
            "create_subject",
            "新建科目。name 必填；initial 省略时取名称首字；teacher_name、is_outdoor 可选。重名会失败。",
            "{\"profile\":\"\",\"name\":\"体育\",\"initial\":\"体\",\"is_outdoor\":true}",
            true,
            CreateSubjectAdminAsync));

        tools.Add(new AgentTool(
            "update_subject",
            "修改科目名称、简称、任课教师或是否户外。subject 可传名称或 id；只改传入的字段。",
            "{\"profile\":\"\",\"subject\":\"体育\",\"teacher_name\":\"王老师\"}",
            true,
            UpdateSubjectAdminAsync));

        tools.Add(new AgentTool(
            "delete_subject",
            "删除科目。必须 confirm:true；被任何课表课程或时间表默认科目引用时拒绝并列出引用。",
            "{\"profile\":\"\",\"subject\":\"体育\",\"confirm\":true}",
            true,
            DeleteSubjectAdminAsync));

        tools.Add(new AgentTool(
            "create_class_plan_group",
            "新建课表群。name 必填；select:true 时设为该档案当前选中的课表群。重名会失败。",
            "{\"profile\":\"\",\"name\":\"新群\",\"select\":false}",
            true,
            CreateClassPlanGroupAdminAsync));

        tools.Add(new AgentTool(
            "update_class_plan_group",
            "重命名课表群。group 可传群名或 id；不能与其它群重名。",
            "{\"profile\":\"\",\"group\":\"新群\",\"name\":\"新群2\"}",
            true,
            UpdateClassPlanGroupAdminAsync));

        tools.Add(new AgentTool(
            "delete_class_plan_group",
            "删除课表群。必须 confirm:true；默认群、全局群、当前选中群、临时群或被任何课表使用的群会被拒绝。",
            "{\"profile\":\"\",\"group\":\"新群2\",\"confirm\":true}",
            true,
            DeleteClassPlanGroupAdminAsync));

        tools.Add(new AgentTool(
            "set_ordered_class_plan",
            "为某一天预定课表（写入 OrderedSchedules）。date 用 yyyy-MM-dd；plan 为课表名称或 id。到该日期时优先使用预定的课表。",
            "{\"profile\":\"\",\"date\":\"2026-12-18\",\"plan\":\"周五课表\"}",
            true,
            SetOrderedClassPlanAdminAsync));

        tools.Add(new AgentTool(
            "remove_ordered_class_plan",
            "移除某一天的预定课表（不影响课表本身）。date 用 yyyy-MM-dd。",
            "{\"profile\":\"\",\"date\":\"2026-12-18\"}",
            true,
            RemoveOrderedClassPlanAdminAsync));
    }

    // ------------------------------------------------------------------
    // 档案读写基础设施
    // ------------------------------------------------------------------

    private static ProfileService GetProfileAdminService()
    {
        try
        {
            return ClassIslandBridge.Profile as ProfileService ?? ClassIslandBridge.TryGet<ProfileService>();
        }
        catch
        {
            return null;
        }
    }

    private static string GetProfileAdminDirectory()
    {
        var directory = ProfileService.ProfilePath;
        return string.IsNullOrWhiteSpace(directory) ? null : directory;
    }

    private static string GetCurrentProfileAdminFile(ProfileService service)
    {
        var current = service?.CurrentProfilePath;
        if (!string.IsNullOrWhiteSpace(current))
        {
            return Path.GetFileName(current);
        }

        var selected = ClassIslandBridge.Settings?.SelectedProfile;
        return string.IsNullOrWhiteSpace(selected) ? null : Path.GetFileName(selected);
    }

    private static bool IsProfileCurrentAlias(string value)
    {
        return string.Equals(value, "current", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "now", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "当前", StringComparison.Ordinal) ||
               string.Equals(value, "现在", StringComparison.Ordinal) ||
               string.Equals(value, "本档案", StringComparison.Ordinal);
    }

    private static bool TryNormalizeProfileFileName(string raw, out string fileName, out string error)
    {
        fileName = null;
        error = null;
        var text = (raw ?? string.Empty).Trim();
        if (text.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            text = text.Substring(0, text.Length - ".json".Length);
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "档案名称不能为空";
            return false;
        }

        if (text.StartsWith('.') || text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            text.Contains('/') || text.Contains('\\'))
        {
            error = "档案名称包含非法字符或路径，只能填写 Profiles 下的单个文件名。";
            return false;
        }

        if (text.Length > 100)
        {
            error = "档案名称过长（最多 100 个字符）。";
            return false;
        }

        fileName = text + ".json";
        return true;
    }

    private static bool TryResolveProfileEditContext(
        string profileArg,
        out ProfileEditContext context,
        out string error)
    {
        context = null;
        error = null;
        var service = GetProfileAdminService();
        if (service is null)
        {
            error = "ClassIsland 档案服务尚未就绪";
            return false;
        }

        var directory = GetProfileAdminDirectory();
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            error = "找不到 ClassIsland 档案目录";
            return false;
        }

        var currentFile = GetCurrentProfileAdminFile(service);
        var requested = profileArg?.Trim();
        if (string.IsNullOrWhiteSpace(requested) || IsProfileCurrentAlias(requested))
        {
            requested = currentFile;
        }

        if (string.IsNullOrWhiteSpace(requested))
        {
            error = "无法确定当前档案；请显式传入 profile 参数。";
            return false;
        }

        if (!TryNormalizeProfileFileName(requested, out var fileName, out error))
        {
            return false;
        }

        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            var match = Directory.GetFiles(directory, "*.json")
                .FirstOrDefault(file => string.Equals(Path.GetFileName(file), fileName, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                error = $"档案「{profileArg}」不存在。可用档案：{string.Join("、", ListProfileAdminFiles(directory))}";
                return false;
            }

            path = match;
            fileName = Path.GetFileName(match);
        }

        var isCurrent = !string.IsNullOrWhiteSpace(currentFile) &&
                        string.Equals(fileName, currentFile, StringComparison.OrdinalIgnoreCase);
        Profile profile;
        if (isCurrent)
        {
            profile = service.Profile;
        }
        else
        {
            if (!TryLoadProfileAdminFile(path, out profile, out error))
            {
                return false;
            }
        }

        if (profile is null)
        {
            error = $"档案「{fileName}」内容为空";
            return false;
        }

        context = new ProfileEditContext
        {
            Service = service,
            Profile = profile,
            FileName = fileName,
            FilePath = path,
            IsCurrent = isCurrent
        };
        return true;
    }

    private static bool TryLoadProfileAdminFile(string path, out Profile profile, out string error)
    {
        profile = null;
        error = null;
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        try
        {
            profile = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), options);
            return profile is not null;
        }
        catch (Exception mainError)
        {
            var backup = path + ".bak";
            if (File.Exists(backup))
            {
                try
                {
                    profile = JsonSerializer.Deserialize<Profile>(File.ReadAllText(backup), options);
                    if (profile is not null)
                    {
                        return true;
                    }
                }
                catch
                {
                    // 继续返回主文件错误。
                }
            }

            error = $"读取档案「{Path.GetFileName(path)}」失败：{mainError.Message}";
            return false;
        }
    }

    private static List<string> ListProfileAdminFiles(string directory)
    {
        try
        {
            return Directory.GetFiles(directory, "*.json")
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name) && !name.StartsWith('.'))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static bool ExecuteProfileEdit(ProfileEditContext context, Action edit, out string error)
    {
        error = null;
        Exception failure = null;
        if (context.IsCurrent)
        {
            UiThread.Run(() =>
            {
                try
                {
                    edit();
                    context.Service.SaveProfile();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
        }
        else
        {
            try
            {
                edit();
                ConfigureFileHelper.SaveConfig(context.FilePath, context.Profile);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }

        if (failure is not null)
        {
            error = "保存档案失败：" + failure.Message;
            return false;
        }

        return true;
    }

    private static void RefreshProfileWiring(Profile profile)
    {
        var method = typeof(Profile).GetMethod(
            "RefreshTimeLayouts",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (method is null)
        {
            throw new InvalidOperationException("无法刷新课表与时间表的内部引用（RefreshTimeLayouts 不存在）。");
        }

        method.Invoke(profile, null);
    }

    private static void RefreshClassPlanClasses(ClassPlan plan)
    {
        var method = typeof(ClassPlan).GetMethod(
            "RefreshClassesList",
            BindingFlags.Instance | BindingFlags.NonPublic,
            null,
            new[] { typeof(bool) },
            null);
        method?.Invoke(plan, new object[] { false });
    }

    // ------------------------------------------------------------------
    // 查找、解析与格式化
    // ------------------------------------------------------------------

    private static TimeLayout FindProfileTimeLayout(Profile profile, string nameOrId, out string error)
    {
        error = null;
        var key = (nameOrId ?? string.Empty).Trim();
        if (key.Length == 0)
        {
            error = "缺少 layout（时间表名称或 ID）";
            return null;
        }

        if (Guid.TryParse(key, out var id) && profile.TimeLayouts.TryGetValue(id, out var byId))
        {
            return byId;
        }

        var exact = profile.TimeLayouts
            .Where(pair => pair.Value is not null && string.Equals(pair.Value.Name, key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var fuzzy = profile.TimeLayouts
            .Where(pair => pair.Value is not null && !string.IsNullOrWhiteSpace(pair.Value.Name) &&
                           pair.Value.Name.Contains(key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        if (fuzzy.Count == 1)
        {
            return fuzzy[0];
        }

        var available = string.Join("、", profile.TimeLayouts.Values.Where(layout => layout is not null).Select(layout => layout.Name));
        error = fuzzy.Count > 1
            ? $"「{key}」匹配到多个时间表：{string.Join("、", fuzzy.Select(layout => layout.Name))}，请写全名。"
            : $"没有找到时间表「{key}」。可用：{available}";
        return null;
    }

    private static ClassPlan FindProfileClassPlan(Profile profile, string nameOrId, out string error)
    {
        error = null;
        var key = (nameOrId ?? string.Empty).Trim();
        if (key.Length == 0)
        {
            error = "缺少 plan（课表名称或 ID）";
            return null;
        }

        if (Guid.TryParse(key, out var id) && profile.ClassPlans.TryGetValue(id, out var byId))
        {
            return byId;
        }

        var exact = profile.ClassPlans
            .Where(pair => pair.Value is not null && string.Equals(pair.Value.Name, key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var fuzzy = profile.ClassPlans
            .Where(pair => pair.Value is not null && !string.IsNullOrWhiteSpace(pair.Value.Name) &&
                           pair.Value.Name.Contains(key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        if (fuzzy.Count == 1)
        {
            return fuzzy[0];
        }

        var available = string.Join("、", profile.ClassPlans.Values.Where(plan => plan is not null).Select(plan => plan.Name));
        error = fuzzy.Count > 1
            ? $"「{key}」匹配到多个课表：{string.Join("、", fuzzy.Select(plan => plan.Name))}，请写全名或 ID。"
            : $"没有找到课表「{key}」。可用：{available}";
        return null;
    }

    private static Guid? ResolveProfileSubjectId(Profile profile, string subjectText, out string error)
    {
        error = null;
        var text = (subjectText ?? string.Empty).Trim();
        if (text.Length == 0 || text is "空" or "空课" or "无" or "清空" or "-")
        {
            return Guid.Empty;
        }

        if (Guid.TryParse(text, out var id))
        {
            if (id == Guid.Empty || profile.Subjects.ContainsKey(id))
            {
                return id;
            }

            error = $"科目 ID「{text}」不存在。";
            return null;
        }

        var exact = profile.Subjects
            .Where(pair => pair.Value is not null && string.Equals(pair.Value.Name, text, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (exact.Count == 1)
        {
            return exact[0].Key;
        }

        var fuzzy = profile.Subjects
            .Where(pair => pair.Value is not null && !string.IsNullOrWhiteSpace(pair.Value.Name) &&
                           pair.Value.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (fuzzy.Count == 1)
        {
            return fuzzy[0].Key;
        }

        var available = string.Join("、", profile.Subjects.Values.Where(subject => subject is not null).Select(subject => subject.Name));
        error = fuzzy.Count > 1
            ? $"「{text}」匹配到多个科目：{string.Join("、", fuzzy.Select(pair => pair.Value.Name))}，请写全名。"
            : $"档案里没有科目「{text}」。可用科目：{available}";
        return null;
    }

    private static Subject FindProfileSubject(Profile profile, string nameOrId, out string error)
    {
        error = null;
        var key = (nameOrId ?? string.Empty).Trim();
        if (key.Length == 0)
        {
            error = "缺少 subject（科目名称或 ID）";
            return null;
        }

        if (Guid.TryParse(key, out var id) && profile.Subjects.TryGetValue(id, out var byId))
        {
            return byId;
        }

        var exact = profile.Subjects
            .Where(pair => pair.Value is not null && string.Equals(pair.Value.Name, key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var fuzzy = profile.Subjects
            .Where(pair => pair.Value is not null && !string.IsNullOrWhiteSpace(pair.Value.Name) &&
                           pair.Value.Name.Contains(key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        if (fuzzy.Count == 1)
        {
            return fuzzy[0];
        }

        var available = string.Join("、", profile.Subjects.Values.Where(subject => subject is not null).Select(subject => subject.Name));
        error = fuzzy.Count > 1
            ? $"「{key}」匹配到多个科目：{string.Join("、", fuzzy.Select(subject => subject.Name))}，请写全名或 ID。"
            : $"没有找到科目「{key}」。可用：{available}";
        return null;
    }

    private static bool TryResolveProfileGroup(
        Profile profile,
        string nameOrId,
        out Guid groupId,
        out string error)
    {
        groupId = Guid.Empty;
        error = null;
        var key = (nameOrId ?? string.Empty).Trim();
        if (key.Length == 0)
        {
            error = "缺少 group（课表群名称或 ID）";
            return false;
        }

        if (key is "默认" or "default")
        {
            groupId = ClassPlanGroup.DefaultGroupGuid;
            return true;
        }

        if (key is "全局" or "全局课表群" or "global")
        {
            groupId = ClassPlanGroup.GlobalGroupGuid;
            return true;
        }

        if (Guid.TryParse(key, out var id) && profile.ClassPlanGroups.ContainsKey(id))
        {
            groupId = id;
            return true;
        }

        var exact = profile.ClassPlanGroups
            .Where(pair => pair.Value is not null && string.Equals(pair.Value.Name, key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .ToList();
        if (exact.Count == 1)
        {
            groupId = exact[0];
            return true;
        }

        var available = string.Join("、", profile.ClassPlanGroups.Values.Where(group => group is not null).Select(group => group.Name));
        error = $"没有找到课表群「{key}」。可用：{available}";
        return false;
    }

    private static string GetProfileGroupName(Profile profile, Guid id)
    {
        return profile.ClassPlanGroups.TryGetValue(id, out var group) ? group?.Name : null;
    }

    private static bool TryParseProfileWeekDay(string text, out int weekDay)
    {
        weekDay = 0;
        var value = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            if (number is >= 0 and <= 6)
            {
                weekDay = number;
                return true;
            }

            return false;
        }

        weekDay = value switch
        {
            "sun" or "sunday" or "周日" or "周天" or "星期日" or "星期天" or "日" or "天" => 0,
            "mon" or "monday" or "周一" or "星期一" or "礼拜一" or "一" => 1,
            "tue" or "tues" or "tuesday" or "周二" or "星期二" or "礼拜二" or "二" => 2,
            "wed" or "wednesday" or "周三" or "星期三" or "礼拜三" or "三" => 3,
            "thu" or "thur" or "thurs" or "thursday" or "周四" or "星期四" or "礼拜四" or "四" => 4,
            "fri" or "friday" or "周五" or "星期五" or "礼拜五" or "五" => 5,
            "sat" or "saturday" or "周六" or "星期六" or "礼拜六" or "六" => 6,
            _ => -1
        };
        return weekDay >= 0;
    }

    private static string ProfileWeekDayName(int weekDay)
    {
        return weekDay switch
        {
            1 => "周一",
            2 => "周二",
            3 => "周三",
            4 => "周四",
            5 => "周五",
            6 => "周六",
            0 => "周日",
            _ => weekDay.ToString(CultureInfo.InvariantCulture)
        };
    }

    private static bool TryParseProfileTime(string text, out TimeSpan value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (!TimeSpan.TryParse(text.Trim(), CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        return value >= TimeSpan.Zero && value < TimeSpan.FromDays(1);
    }

    private static string ProfileTimeText(TimeSpan time) => time.ToString(@"hh\:mm");

    private static bool TryParseProfileTimeType(string text, out int type)
    {
        type = 0;
        var value = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            if (number is >= 0 and <= 3)
            {
                type = number;
                return true;
            }

            return false;
        }

        type = value switch
        {
            "class" or "lesson" or "上课" or "课" => 0,
            "break" or "rest" or "课间" => 1,
            "split" or "separator" or "分割" or "分割线" => 2,
            "action" or "行动" => 3,
            _ => -1
        };
        return type >= 0;
    }

    private static string ProfileTimeTypeName(int type)
    {
        return type switch
        {
            0 => "上课",
            1 => "课间",
            2 => "分割线",
            3 => "行动",
            _ => "未知"
        };
    }

    private static bool HasProfileAdminArg(JsonElement args, string name)
    {
        return args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out _);
    }

    private static bool TryReadProfileAdminInt(JsonElement args, string name, out int value)
    {
        value = 0;
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var element) ||
            element.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value))
        {
            return true;
        }

        return element.ValueKind == JsonValueKind.String &&
               int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseProfileDate(string text, out DateTime date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (DateTime.TryParseExact(
                text.Trim(),
                new[] { "yyyy-MM-dd", "yyyy/M/d", "yyyy-M-d" },
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out date) ||
            DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            date = date.Date;
            return true;
        }

        return false;
    }

    private static int GetProfileClassCount(TimeLayout layout)
    {
        return layout?.Layouts.Count(item => item is not null && item.TimeType == 0) ?? 0;
    }

    private static bool TryReadProfileClassSubjects(
        JsonElement args,
        Profile profile,
        int expectedCount,
        out List<Guid> subjectIds,
        out string error)
    {
        subjectIds = null;
        error = null;
        if (!HasProfileAdminArg(args, "classes") ||
            args.GetProperty("classes").ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        var classes = args.GetProperty("classes");
        if (classes.ValueKind != JsonValueKind.Array)
        {
            error = "classes 必须是科目名/科目 id 的数组（空字符串或 null 表示空课）。";
            return false;
        }

        var count = classes.GetArrayLength();
        if (count != expectedCount)
        {
            error = $"classes 给了 {count} 项，但目标时间表有 {expectedCount} 个上课节次（TimeType==0）。必须逐节提供；先 get_time_layout 查看节数。";
            return false;
        }

        var list = new List<Guid>(count);
        var index = 0;
        foreach (var element in classes.EnumerateArray())
        {
            index++;
            if (element.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            {
                error = $"classes 第 {index} 项必须是科目名、科目 id 或 null。";
                return false;
            }

            var text = element.ValueKind == JsonValueKind.Null ? null : element.GetString();
            var id = ResolveProfileSubjectId(profile, text, out error);
            if (id is null)
            {
                error = $"classes 第 {index} 项：{error}";
                return false;
            }

            list.Add(id.Value);
        }

        subjectIds = list;
        return true;
    }

    private static void ApplyProfileClassSubjects(ClassPlan plan, IReadOnlyList<Guid> subjectIds)
    {
        if (subjectIds is null)
        {
            return;
        }

        for (var i = 0; i < plan.Classes.Count && i < subjectIds.Count; i++)
        {
            var info = plan.Classes[i];
            if (info is null)
            {
                continue;
            }

            info.SubjectId = subjectIds[i];
            info.IsEnabled = true;
            info.IsChangedClass = false;
        }
    }

    private static bool TryReadProfileTimeLayoutItems(
        JsonElement args,
        Profile profile,
        out List<TimeLayoutItem> items,
        out string error)
    {
        items = new List<TimeLayoutItem>();
        error = null;
        if (!HasProfileAdminArg(args, "items") ||
            args.GetProperty("items").ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        var array = args.GetProperty("items");
        if (array.ValueKind != JsonValueKind.Array)
        {
            error = "items 必须是时间点数组。";
            return false;
        }

        TimeSpan? lastStart = null;
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            index++;
            if (element.ValueKind != JsonValueKind.Object)
            {
                error = $"items 第 {index} 项必须是对象。";
                return false;
            }

            var startText = JsonUtil.GetString(element, "start");
            var endText = JsonUtil.GetString(element, "end");
            if (!TryParseProfileTime(startText, out var start) || !TryParseProfileTime(endText, out var end))
            {
                error = $"items 第 {index} 项 start/end 必须是 HH:mm 或 HH:mm:ss。";
                return false;
            }

            if (end < start)
            {
                error = $"items 第 {index} 项 end 早于 start。";
                return false;
            }

            var typeText = JsonUtil.GetString(element, "type", "0");
            if (!TryParseProfileTimeType(typeText, out var type))
            {
                error = $"items 第 {index} 项 type 非法；可用 0/1/2/3 或 class/break/split/action/上课/课间/分割/行动。";
                return false;
            }

            if (type == 2 && start != end)
            {
                error = $"items 第 {index} 项是分割线（type=2），start 必须等于 end。";
                return false;
            }

            var defaultSubjectText = JsonUtil.GetString(element, "default_subject");
            var defaultClassId = Guid.Empty;
            if (!string.IsNullOrWhiteSpace(defaultSubjectText))
            {
                var subjectId = ResolveProfileSubjectId(profile, defaultSubjectText, out error);
                if (subjectId is null)
                {
                    error = $"items 第 {index} 项 default_subject：{error}";
                    return false;
                }

                defaultClassId = subjectId.Value;
            }

            ActionSet actionSet = null;
            if (type == 3 && element.TryGetProperty("action_set", out var rawActionSet) &&
                rawActionSet.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                try
                {
                    actionSet = JsonSerializer.Deserialize<ActionSet>(rawActionSet.GetRawText());
                }
                catch (Exception ex)
                {
                    error = $"items 第 {index} 项 action_set 无法解析：{ex.Message}";
                    return false;
                }
            }

            if (lastStart.HasValue && start < lastStart.Value)
            {
                error = $"items 第 {index} 项开始时间早于前一项；请按开始时间升序排列。";
                return false;
            }

            lastStart = start;
            items.Add(new TimeLayoutItem
            {
                StartTime = start,
                EndTime = end,
                TimeType = type,
                IsHideDefault = JsonUtil.GetBool(element, "hidden", false),
                DefaultClassId = defaultClassId,
                BreakName = JsonUtil.GetString(element, "break_name") ?? string.Empty,
                ActionSet = actionSet
            });
        }

        return true;
    }

    private static object SerializeProfileActionSet(ActionSet actionSet)
    {
        if (actionSet is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.SerializeToElement(actionSet);
        }
        catch
        {
            return null;
        }
    }

    private static object BuildProfileClassPlanSummary(
        Profile profile,
        Guid id,
        ClassPlan plan,
        ClassPlan currentPlan)
    {
        var layout = profile.TimeLayouts.TryGetValue(plan.TimeLayoutId, out var found)
            ? found
            : plan.TimeLayout;
        return new
        {
            id,
            name = plan.Name,
            timeLayoutId = plan.TimeLayoutId,
            timeLayout = layout?.Name,
            weekDay = plan.TimeRule?.WeekDay ?? 0,
            weekDayName = ProfileWeekDayName(plan.TimeRule?.WeekDay ?? 0),
            weekCountDiv = plan.TimeRule?.WeekCountDiv ?? 0,
            weekCountDivTotal = plan.TimeRule?.WeekCountDivTotal ?? 0,
            groupId = plan.AssociatedGroup,
            group = GetProfileGroupName(profile, plan.AssociatedGroup),
            enabled = plan.IsEnabled,
            overlay = plan.IsOverlay,
            overlaySourceId = plan.OverlaySourceId,
            isCurrent = currentPlan is not null && ReferenceEquals(plan, currentPlan),
            classCount = plan.Classes.Count
        };
    }

    private static object BuildProfileClassPlanDetail(
        ProfileEditContext context,
        ClassPlan plan,
        ClassPlan currentPlan)
    {
        var profile = context.Profile;
        var layout = profile.TimeLayouts.TryGetValue(plan.TimeLayoutId, out var found)
            ? found
            : plan.TimeLayout;
        var classes = new List<object>();
        var layoutClassItems = layout?.Layouts
            .Where(item => item is not null && item.TimeType == 0)
            .ToList() ?? new List<TimeLayoutItem>();
        var classInfos = plan.Classes.ToList();
        for (var index = 0; index < classInfos.Count; index++)
        {
            var info = classInfos[index];
            if (info is null)
            {
                continue;
            }

            var layoutItem = index < layoutClassItems.Count ? layoutClassItems[index] : null;
            var subject = info.SubjectId == Guid.Empty
                ? null
                : profile.Subjects.TryGetValue(info.SubjectId, out var foundSubject) ? foundSubject : null;
            classes.Add(new
            {
                period = index + 1,
                subjectId = info.SubjectId,
                subject = subject?.Name,
                initial = subject?.Initial,
                empty = info.SubjectId == Guid.Empty,
                enabled = info.IsEnabled,
                changed = info.IsChangedClass,
                hidden = layoutItem?.IsHideDefault ?? false,
                start = layoutItem is null ? null : ProfileTimeText(layoutItem.StartTime),
                end = layoutItem is null ? null : ProfileTimeText(layoutItem.EndTime)
            });
        }

        return new
        {
            profile = context.FileName,
            id = profile.ClassPlans.FirstOrDefault(pair => ReferenceEquals(pair.Value, plan)).Key,
            name = plan.Name,
            timeLayoutId = plan.TimeLayoutId,
            timeLayout = layout?.Name,
            weekDay = plan.TimeRule?.WeekDay ?? 0,
            weekDayName = ProfileWeekDayName(plan.TimeRule?.WeekDay ?? 0),
            weekCountDiv = plan.TimeRule?.WeekCountDiv ?? 0,
            weekCountDivTotal = plan.TimeRule?.WeekCountDivTotal ?? 0,
            groupId = plan.AssociatedGroup,
            group = GetProfileGroupName(profile, plan.AssociatedGroup),
            enabled = plan.IsEnabled,
            overlay = plan.IsOverlay,
            overlaySourceId = plan.OverlaySourceId,
            overlaySetupTime = plan.OverlaySetupTime,
            isCurrent = currentPlan is not null && ReferenceEquals(plan, currentPlan),
            classes
        };
    }

    private static object BuildProfileTimeLayoutDetail(
        ProfileEditContext context,
        Guid id,
        TimeLayout layout)
    {
        var profile = context.Profile;
        var items = new List<object>();
        for (var i = 0; i < layout.Layouts.Count; i++)
        {
            var item = layout.Layouts[i];
            items.Add(new
            {
                index = i,
                start = ProfileTimeText(item.StartTime),
                end = ProfileTimeText(item.EndTime),
                type = item.TimeType,
                typeName = ProfileTimeTypeName(item.TimeType),
                hidden = item.IsHideDefault,
                defaultSubjectId = item.DefaultClassId,
                defaultSubject = item.DefaultClassId != Guid.Empty &&
                                  profile.Subjects.TryGetValue(item.DefaultClassId, out var subject)
                    ? subject?.Name
                    : null,
                breakName = item.BreakName,
                actionSet = SerializeProfileActionSet(item.ActionSet)
            });
        }

        return new
        {
            profile = context.FileName,
            id,
            name = layout.Name,
            overlay = layout.IsOverlay,
            itemCount = layout.Layouts.Count,
            classCount = GetProfileClassCount(layout),
            usedBy = profile.ClassPlans
                .Where(pair => pair.Value is not null && pair.Value.TimeLayoutId == id)
                .Select(pair => pair.Value.Name)
                .ToList(),
            items
        };
    }

    private static object BuildProfileSummary(ProfileEditContext context, ClassPlan currentPlan)
    {
        var profile = context.Profile;
        var timeLayouts = profile.TimeLayouts.Select(pair =>
        {
            var layout = pair.Value;
            return new
            {
                id = pair.Key,
                name = layout?.Name,
                itemCount = layout?.Layouts.Count ?? 0,
                classCount = GetProfileClassCount(layout),
                overlay = layout?.IsOverlay ?? false,
                usedBy = profile.ClassPlans
                    .Where(plan => plan.Value is not null && plan.Value.TimeLayoutId == pair.Key)
                    .Select(plan => plan.Value.Name)
                    .ToList()
            };
        }).ToList();

        var classPlans = profile.ClassPlans
            .Where(pair => pair.Value is not null)
            .Select(pair => BuildProfileClassPlanSummary(profile, pair.Key, pair.Value, currentPlan))
            .ToList();

        var groups = profile.ClassPlanGroups.Select(pair => new
        {
            id = pair.Key,
            name = pair.Value?.Name,
            isGlobal = pair.Value?.IsGlobal ?? false,
            selected = pair.Key == profile.SelectedClassPlanGroupId,
            planCount = profile.ClassPlans.Count(plan => plan.Value is not null && plan.Value.AssociatedGroup == pair.Key)
        }).ToList();

        var subjects = profile.Subjects
            .Where(pair => pair.Value is not null)
            .Select(pair => new
            {
                id = pair.Key,
                name = pair.Value.Name,
                initial = pair.Value.Initial,
                teacher = pair.Value.TeacherName,
                isOutDoor = pair.Value.IsOutDoor
            })
            .ToList();

        var orderedSchedules = profile.OrderedSchedules
            .OrderBy(pair => pair.Key)
            .Select(pair => new
            {
                date = pair.Key.ToString("yyyy-MM-dd"),
                classPlanId = pair.Value?.ClassPlanId,
                classPlan = pair.Value is not null &&
                            profile.ClassPlans.TryGetValue(pair.Value.ClassPlanId, out var plan)
                    ? plan?.Name
                    : null
            })
            .ToList();

        return new
        {
            file = context.FileName,
            isCurrent = context.IsCurrent,
            id = profile.Id,
            name = profile.Name,
            selectedClassPlanGroupId = profile.SelectedClassPlanGroupId,
            groups,
            timeLayouts,
            classPlans,
            subjects,
            orderedSchedules
        };
    }

    // ------------------------------------------------------------------
    // 查询工具
    // ------------------------------------------------------------------

    private static Task<ToolOutcome> GetProfileAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        try
        {
            var currentPlan = context.IsCurrent ? ClassIslandBridge.Lessons?.CurrentClassPlan : null;
            var result = BuildProfileSummary(context, currentPlan);
            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(result)));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取档案失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> ListTimeLayoutsAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var profile = context.Profile;
        var layouts = profile.TimeLayouts.Select(pair => new
        {
            id = pair.Key,
            name = pair.Value?.Name,
            itemCount = pair.Value?.Layouts.Count ?? 0,
            classCount = GetProfileClassCount(pair.Value),
            overlay = pair.Value?.IsOverlay ?? false,
            usedBy = profile.ClassPlans
                .Where(plan => plan.Value is not null && plan.Value.TimeLayoutId == pair.Key)
                .Select(plan => plan.Value.Name)
                .ToList()
        }).ToList();

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            profile = context.FileName,
            count = layouts.Count,
            timeLayouts = layouts
        })));
    }

    private static Task<ToolOutcome> GetTimeLayoutAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var layout = FindProfileTimeLayout(context.Profile, JsonUtil.GetString(args, "layout"), out error);
        if (layout is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        try
        {
            var id = context.Profile.TimeLayouts.FirstOrDefault(pair => ReferenceEquals(pair.Value, layout)).Key;
            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(BuildProfileTimeLayoutDetail(context, id, layout))));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取时间表失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> GetClassPlanAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var plan = FindProfileClassPlan(context.Profile, JsonUtil.GetString(args, "plan"), out error);
        if (plan is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        try
        {
            var currentPlan = context.IsCurrent ? ClassIslandBridge.Lessons?.CurrentClassPlan : null;
            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(BuildProfileClassPlanDetail(context, plan, currentPlan))));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取课表失败：" + ex.Message));
        }
    }

    // ------------------------------------------------------------------
    // 档案 CRUD
    // ------------------------------------------------------------------

    private static Task<ToolOutcome> CreateProfileAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var nameText = JsonUtil.GetString(args, "name");
        if (!TryNormalizeProfileFileName(nameText, out var fileName, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var service = GetProfileAdminService();
        var directory = GetProfileAdminDirectory();
        if (service is null || string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务或档案目录尚未就绪"));
        }

        var targetPath = Path.Combine(directory, fileName);
        if (File.Exists(targetPath))
        {
            return Task.FromResult(ToolOutcome.Fail($"档案「{fileName}」已存在。"));
        }

        var copyFrom = JsonUtil.GetString(args, "copy_from");
        try
        {
            if (!string.IsNullOrWhiteSpace(copyFrom))
            {
                if (!TryResolveProfileEditContext(copyFrom, out var source, out error))
                {
                    return Task.FromResult(ToolOutcome.Fail(error));
                }

                if (string.Equals(Path.GetFullPath(source.FilePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(ToolOutcome.Fail("不能把档案复制到它自己。"));
                }

                Exception saveFailure = null;
                if (source.IsCurrent)
                {
                    UiThread.Run(() =>
                    {
                        try
                        {
                            source.Service.SaveProfile();
                        }
                        catch (Exception ex)
                        {
                            saveFailure = ex;
                        }
                    });
                }

                if (saveFailure is not null)
                {
                    return Task.FromResult(ToolOutcome.Fail("复制前保存当前档案失败：" + saveFailure.Message));
                }

                File.Copy(source.FilePath, targetPath, overwrite: false);
                TryLoadProfileAdminFile(targetPath, out var copied, out _);
                return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
                {
                    ok = true,
                    file = fileName,
                    path = targetPath,
                    copiedFrom = source.FileName,
                    id = copied?.Id,
                    classPlans = copied?.ClassPlans.Count ?? 0,
                    timeLayouts = copied?.TimeLayouts.Count ?? 0,
                    subjects = copied?.Subjects.Count ?? 0,
                    message = "已复制档案；使用 switch_profile 可切换为当前档案。"
                })));
            }

            var profile = new Profile { Id = Guid.NewGuid() };
            var current = service.Profile;
            if (current is not null)
            {
                foreach (var group in current.ClassPlanGroups)
                {
                    if (group.Value is null)
                    {
                        continue;
                    }

                    profile.ClassPlanGroups[group.Key] = new ClassPlanGroup
                    {
                        Name = group.Value.Name,
                        IsGlobal = group.Value.IsGlobal
                    };
                }

                if (current.ClassPlanGroups.ContainsKey(current.SelectedClassPlanGroupId))
                {
                    profile.SelectedClassPlanGroupId = current.SelectedClassPlanGroupId;
                }

                foreach (var subject in current.Subjects)
                {
                    if (subject.Value is null)
                    {
                        continue;
                    }

                    profile.Subjects[subject.Key] = new Subject
                    {
                        Name = subject.Value.Name,
                        Initial = subject.Value.Initial,
                        TeacherName = subject.Value.TeacherName,
                        IsOutDoor = subject.Value.IsOutDoor
                    };
                }
            }

            ConfigureFileHelper.SaveConfig(targetPath, profile);
            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                file = fileName,
                path = targetPath,
                id = profile.Id,
                classPlans = profile.ClassPlans.Count,
                timeLayouts = profile.TimeLayouts.Count,
                subjects = profile.Subjects.Count,
                message = "已创建空白档案（带入当前档案的科目和课表群）；使用 switch_profile 可切换为当前档案。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("新建档案失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> UpdateProfileAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var hasName = HasProfileAdminArg(args, "name");
        var hasGroup = HasProfileAdminArg(args, "selected_group");
        if (!hasName && !hasGroup)
        {
            return Task.FromResult(ToolOutcome.Fail("至少提供 name 或 selected_group 之一。"));
        }

        Guid groupId = Guid.Empty;
        if (hasGroup)
        {
            if (!TryResolveProfileGroup(context.Profile, JsonUtil.GetString(args, "selected_group"), out groupId, out error))
            {
                return Task.FromResult(ToolOutcome.Fail(error));
            }
        }

        if (!ExecuteProfileEdit(context, () =>
            {
                if (hasName)
                {
                    context.Profile.Name = JsonUtil.GetString(args, "name") ?? string.Empty;
                }

                if (hasGroup)
                {
                    context.Profile.SelectedClassPlanGroupId = groupId;
                }
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            name = context.Profile.Name,
            selectedClassPlanGroupId = context.Profile.SelectedClassPlanGroupId,
            selectedClassPlanGroup = GetProfileGroupName(context.Profile, context.Profile.SelectedClassPlanGroupId),
            message = "档案设置已保存。"
        })));
    }

    private static async Task<ToolOutcome> RenameProfileAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "name"), out var context, out var error))
        {
            return ToolOutcome.Fail(error);
        }

        var newNameText = JsonUtil.GetString(args, "new_name");
        if (!TryNormalizeProfileFileName(newNameText, out var newFileName, out error))
        {
            return ToolOutcome.Fail(error);
        }

        var oldFileName = context.FileName;
        if (string.Equals(newFileName, oldFileName, StringComparison.OrdinalIgnoreCase))
        {
            return ToolOutcome.Fail("新名称与当前文件名相同。");
        }

        var directory = GetProfileAdminDirectory();
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return ToolOutcome.Fail("找不到 ClassIsland 档案目录");
        }

        var newPath = Path.Combine(directory, newFileName);
        if (File.Exists(newPath))
        {
            return ToolOutcome.Fail($"目标档案「{newFileName}」已存在。");
        }

        try
        {
            if (context.FileName.StartsWith("_management", StringComparison.OrdinalIgnoreCase))
            {
                return ToolOutcome.Fail("_management 档案由集控管理，不能重命名。");
            }

            if (context.IsCurrent)
            {
                // 先确保当前档案已落盘，再移动文件。
                Exception saveFailure = null;
                UiThread.Run(() =>
                {
                    try
                    {
                        context.Service.SaveProfile();
                    }
                    catch (Exception ex)
                    {
                        saveFailure = ex;
                    }
                });
                if (saveFailure is not null)
                {
                    return ToolOutcome.Fail("重命名前保存当前档案失败：" + saveFailure.Message);
                }
            }

            File.Move(context.FilePath, newPath);
            var oldBak = context.FilePath + ".bak";
            if (File.Exists(oldBak))
            {
                try
                {
                    var newBak = newPath + ".bak";
                    if (File.Exists(newBak))
                    {
                        File.Delete(newBak);
                    }

                    File.Move(oldBak, newBak);
                }
                catch
                {
                    // 备份文件移动失败不影响档案重命名。
                }
            }

            Exception failure = null;
            var settingsService = ClassIslandBridge.SettingsService;
            var settings = settingsService?.Settings;
            UiThread.Run(() =>
            {
                try
                {
                    if (context.IsCurrent)
                    {
                        context.Service.CurrentProfilePath = newFileName;
                    }

                    if (settings is not null &&
                        (context.IsCurrent ||
                         string.Equals(settings.SelectedProfile, oldFileName, StringComparison.OrdinalIgnoreCase)))
                    {
                        settings.SelectedProfile = newFileName;
                        settingsService.SaveSettings("AIIsland Agent：重命名档案 " + newFileName);
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            if (failure is not null)
            {
                return ToolOutcome.Fail("档案已改名，但同步当前档案设置失败：" + failure.Message + "。请重启 ClassIsland 或手动恢复文件名。");
            }

            if (context.IsCurrent)
            {
                try
                {
                    // LoadProfileAsync 会重新绑定 PropertyChanged 的保存文件名，避免之后继续写回旧文件。
                    await context.Service.LoadProfileAsync();
                }
                catch (Exception ex)
                {
                    return ToolOutcome.Fail("档案已改名并更新设置，但重新加载当前档案失败：" + ex.Message + "。请重启 ClassIsland。");
                }
            }

            return ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                oldName = oldFileName,
                newName = newFileName,
                path = newPath,
                message = context.IsCurrent
                    ? "当前档案已重命名并重新加载，后续保存会写入新文件。"
                    : "档案文件已重命名。"
            }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("重命名档案失败：" + ex.Message);
        }
    }
    private static Task<ToolOutcome> DeleteProfileAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!JsonUtil.GetBool(args, "confirm", false))
        {
            return Task.FromResult(ToolOutcome.Fail("删除档案需要 confirm:true。"));
        }

        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "name"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        if (context.FileName.StartsWith("_management", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(ToolOutcome.Fail("_management 档案由集控管理，不能删除。"));
        }

        if (context.IsCurrent ||
            string.Equals(GetCurrentProfileAdminFile(context.Service), context.FileName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ClassIslandBridge.Settings?.SelectedProfile, context.FileName, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(ToolOutcome.Fail("不能删除当前正在使用或已选中的档案。请先用 switch_profile 切换到其它档案。"));
        }

        try
        {
            File.Delete(context.FilePath);
            var bak = context.FilePath + ".bak";
            if (File.Exists(bak))
            {
                File.Delete(bak);
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                deleted = context.FileName,
                message = "档案已删除。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("删除档案失败：" + ex.Message));
        }
    }

    // ------------------------------------------------------------------
    // 时间表与课表辅助
    // ------------------------------------------------------------------

    private static List<ProfileClassSnapshot> CaptureProfileClasses(ClassPlan plan)
    {
        return plan.Classes
            .Select(info => info is null
                ? new ProfileClassSnapshot()
                : new ProfileClassSnapshot
                {
                    SubjectId = info.SubjectId,
                    IsEnabled = info.IsEnabled,
                    IsChangedClass = info.IsChangedClass
                })
            .ToList();
    }

    private static void RestoreProfileClasses(ClassPlan plan, IReadOnlyList<ProfileClassSnapshot> snapshots)
    {
        if (snapshots is null)
        {
            return;
        }

        for (var i = 0; i < plan.Classes.Count && i < snapshots.Count; i++)
        {
            var info = plan.Classes[i];
            if (info is null)
            {
                continue;
            }

            var snapshot = snapshots[i];
            info.SubjectId = snapshot.SubjectId;
            info.IsEnabled = snapshot.IsEnabled;
            // 最后设置换课标记，避免被 ClassPlan 的重算逻辑覆盖。
            info.IsChangedClass = snapshot.IsChangedClass;
        }
    }

    private static TimeLayoutItem FindMatchingOldProfileItem(
        IReadOnlyList<TimeLayoutItem> oldItems,
        TimeLayoutItem newItem,
        int index)
    {
        var matched = oldItems.FirstOrDefault(old =>
            old is not null && old.TimeType == newItem.TimeType &&
            old.StartTime == newItem.StartTime && old.EndTime == newItem.EndTime) ??
            oldItems.FirstOrDefault(old =>
                old is not null && old.TimeType == newItem.TimeType && old.StartTime == newItem.StartTime);
        if (matched is not null)
        {
            return matched;
        }

        return index >= 0 && index < oldItems.Count &&
               oldItems[index] is not null &&
               oldItems[index].TimeType == newItem.TimeType
            ? oldItems[index]
            : null;
    }

    private static void CopyProfileAttachedObjects(TimeLayoutItem target, TimeLayoutItem source)
    {
        if (source?.AttachedObjects is null || source.AttachedObjects.Count == 0)
        {
            return;
        }

        target.AttachedObjects = new Dictionary<Guid, object>(source.AttachedObjects);
    }

    // ------------------------------------------------------------------
    // 时间表 CRUD
    // ------------------------------------------------------------------

    private static Task<ToolOutcome> CreateTimeLayoutAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var name = JsonUtil.GetString(args, "name")?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 name（时间表名称）。"));
        }

        if (context.Profile.TimeLayouts.Values.Any(layout =>
                layout is not null && string.Equals(layout.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(ToolOutcome.Fail($"时间表「{name}」已存在。"));
        }

        if (!TryReadProfileTimeLayoutItems(args, context.Profile, out var items, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var id = Guid.NewGuid();
        if (!ExecuteProfileEdit(context, () =>
            {
                var layout = new TimeLayout { Name = name };
                foreach (var item in items)
                {
                    layout.Layouts.Add(item);
                }

                context.Profile.TimeLayouts[id] = layout;
                RefreshProfileWiring(context.Profile);
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            id,
            name,
            itemCount = items.Count,
            classCount = items.Count(item => item.TimeType == 0),
            message = "时间表已创建并保存。"
        })));
    }

    private static Task<ToolOutcome> UpdateTimeLayoutAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var layout = FindProfileTimeLayout(context.Profile, JsonUtil.GetString(args, "layout"), out error);
        if (layout is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var hasName = HasProfileAdminArg(args, "new_name");
        var hasItems = HasProfileAdminArg(args, "items") &&
                       args.GetProperty("items").ValueKind != JsonValueKind.Null;
        if (!hasName && !hasItems)
        {
            return Task.FromResult(ToolOutcome.Fail("至少提供 new_name 或 items 之一。"));
        }

        var newName = JsonUtil.GetString(args, "new_name")?.Trim();
        if (hasName && string.IsNullOrWhiteSpace(newName))
        {
            return Task.FromResult(ToolOutcome.Fail("new_name 不能为空。"));
        }

        if (hasName && context.Profile.TimeLayouts.Values.Any(other =>
                other is not null && !ReferenceEquals(other, layout) &&
                string.Equals(other.Name, newName, StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(ToolOutcome.Fail($"时间表「{newName}」已存在。"));
        }

        var oldItems = layout.Layouts.ToList();
        List<TimeLayoutItem> newItems = null;
        if (hasItems)
        {
            if (!TryReadProfileTimeLayoutItems(args, context.Profile, out newItems, out error))
            {
                return Task.FromResult(ToolOutcome.Fail(error));
            }

            for (var i = 0; i < newItems.Count; i++)
            {
                var item = newItems[i];
                var oldItem = FindMatchingOldProfileItem(oldItems, item, i);
                if (oldItem is not null)
                {
                    CopyProfileAttachedObjects(item, oldItem);
                    if (item.TimeType == 3 && item.ActionSet is null)
                    {
                        item.ActionSet = oldItem.ActionSet;
                    }
                }

                if (item.TimeType == 3 && item.ActionSet is null)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"items 第 {i + 1} 项是行动时间点（type=3），但既没有 action_set，也找不到可复用的旧行动组。请提供 action_set 或保留原行动组。"));
                }
            }
        }

        var layoutId = context.Profile.TimeLayouts.FirstOrDefault(pair => ReferenceEquals(pair.Value, layout)).Key;
        var affectedNames = new List<string>();
        var beforeCounts = new List<int>();
        var afterCounts = new List<int>();
        if (!ExecuteProfileEdit(context, () =>
            {
                RefreshProfileWiring(context.Profile);
                if (hasName)
                {
                    layout.Name = newName;
                }

                if (!hasItems)
                {
                    return;
                }

                var affected = context.Profile.ClassPlans
                    .Where(pair => pair.Value is not null && pair.Value.TimeLayoutId == layoutId)
                    .Select(pair => pair.Value)
                    .ToList();
                var snapshots = affected
                    .Select(plan => (Plan: plan, Classes: CaptureProfileClasses(plan)))
                    .ToList();
                foreach (var plan in affected)
                {
                    affectedNames.Add(plan.Name);
                    beforeCounts.Add(plan.Classes.Count);
                }

                foreach (var oldItem in oldItems)
                {
                    layout.RemoveTimePoint(oldItem);
                }

                for (var i = 0; i < newItems.Count; i++)
                {
                    layout.InsertTimePoint(i, newItems[i]);
                }

                foreach (var (plan, classes) in snapshots)
                {
                    RefreshClassPlanClasses(plan);
                    RestoreProfileClasses(plan, classes);
                    afterCounts.Add(plan.Classes.Count);
                }
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            id = layoutId,
            name = layout.Name,
            replacedItems = hasItems,
            itemCount = layout.Layouts.Count,
            classCount = GetProfileClassCount(layout),
            affectedPlans = affectedNames,
            beforeClassCounts = beforeCounts,
            afterClassCounts = afterCounts,
            message = hasItems
                ? "时间表时间点已整体替换；使用该时间表的课表节数与原有科目已同步调整。"
                : "时间表名称已保存。"
        })));
    }

    private static Task<ToolOutcome> DeleteTimeLayoutAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!JsonUtil.GetBool(args, "confirm", false))
        {
            return Task.FromResult(ToolOutcome.Fail("删除时间表需要 confirm:true。"));
        }

        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var layout = FindProfileTimeLayout(context.Profile, JsonUtil.GetString(args, "layout"), out error);
        if (layout is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var layoutId = context.Profile.TimeLayouts.FirstOrDefault(pair => ReferenceEquals(pair.Value, layout)).Key;
        var users = context.Profile.ClassPlans
            .Where(pair => pair.Value is not null && pair.Value.TimeLayoutId == layoutId)
            .Select(pair => pair.Value.Name)
            .ToList();
        if (users.Count > 0)
        {
            return Task.FromResult(ToolOutcome.Fail(
                $"时间表「{layout.Name}」正被课表使用，不能删除：{string.Join("、", users)}。请先修改或删除这些课表。"));
        }

        if (!ExecuteProfileEdit(context, () =>
            {
                context.Profile.TimeLayouts.Remove(layoutId);
                RefreshProfileWiring(context.Profile);
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            deletedLayoutId = layoutId,
            deletedLayoutName = layout.Name,
            message = "时间表已删除。"
        })));
    }

    // ------------------------------------------------------------------
    // 课表 CRUD
    // ------------------------------------------------------------------

    private static Task<ToolOutcome> CreateClassPlanAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var name = JsonUtil.GetString(args, "name")?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 name（课表名称）。"));
        }

        var timeLayout = FindProfileTimeLayout(context.Profile, JsonUtil.GetString(args, "time_layout"), out error);
        if (timeLayout is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var weekDayText = JsonUtil.GetString(args, "week_day");
        if (string.IsNullOrWhiteSpace(weekDayText))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 week_day（0–6 或 周日..周六 / sun..sat）。"));
        }

        if (!TryParseProfileWeekDay(weekDayText, out var weekDay))
        {
            return Task.FromResult(ToolOutcome.Fail("week_day 非法；支持 0–6（0=周日、1=周一…6=周六）或 周日/周一…/sun/mon…。"));
        }

        var div = 0;
        var total = 2;
        if (HasProfileAdminArg(args, "week_count_div"))
        {
            if (!TryReadProfileAdminInt(args, "week_count_div", out div))
            {
                return Task.FromResult(ToolOutcome.Fail("week_count_div 必须是整数。"));
            }
        }

        if (HasProfileAdminArg(args, "week_count_div_total"))
        {
            if (!TryReadProfileAdminInt(args, "week_count_div_total", out total))
            {
                return Task.FromResult(ToolOutcome.Fail("week_count_div_total 必须是整数。"));
            }
        }

        if (total < 1 || div < 0 || div > total)
        {
            return Task.FromResult(ToolOutcome.Fail("多周轮换参数非法：要求 week_count_div_total >= 1 且 0 <= week_count_div <= week_count_div_total。"));
        }

        Guid groupId;
        if (HasProfileAdminArg(args, "group") && !string.IsNullOrWhiteSpace(JsonUtil.GetString(args, "group")))
        {
            if (!TryResolveProfileGroup(context.Profile, JsonUtil.GetString(args, "group"), out groupId, out error))
            {
                return Task.FromResult(ToolOutcome.Fail(error));
            }
        }
        else if (context.Profile.ClassPlanGroups.ContainsKey(context.Profile.SelectedClassPlanGroupId))
        {
            groupId = context.Profile.SelectedClassPlanGroupId;
        }
        else
        {
            groupId = ClassPlanGroup.DefaultGroupGuid;
        }

        var expectedClasses = GetProfileClassCount(timeLayout);
        if (!TryReadProfileClassSubjects(args, context.Profile, expectedClasses, out var subjectIds, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var enabled = !HasProfileAdminArg(args, "enabled") || JsonUtil.GetBool(args, "enabled", true);
        var id = Guid.NewGuid();
        if (!ExecuteProfileEdit(context, () =>
            {
                var plan = new ClassPlan
                {
                    Name = name,
                    TimeLayoutId = context.Profile.TimeLayouts.FirstOrDefault(pair => ReferenceEquals(pair.Value, timeLayout)).Key,
                    IsEnabled = enabled,
                    AssociatedGroup = groupId,
                    TimeRule = new TimeRule
                    {
                        WeekDay = weekDay,
                        WeekCountDiv = div,
                        WeekCountDivTotal = total
                    }
                };
                context.Profile.ClassPlans[id] = plan;
                RefreshProfileWiring(context.Profile);
                ApplyProfileClassSubjects(plan, subjectIds);
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var layoutId = context.Profile.TimeLayouts.FirstOrDefault(pair => ReferenceEquals(pair.Value, timeLayout)).Key;
        var duplicateName = context.Profile.ClassPlans.Any(pair =>
            pair.Value is not null && pair.Key != id &&
            string.Equals(pair.Value.Name, name, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            id,
            name,
            timeLayoutId = layoutId,
            timeLayout = timeLayout.Name,
            weekDay,
            weekDayName = ProfileWeekDayName(weekDay),
            weekCountDiv = div,
            weekCountDivTotal = total,
            groupId,
            group = GetProfileGroupName(context.Profile, groupId),
            enabled,
            classCount = expectedClasses,
            duplicateNameWarning = duplicateName ? $"档案中已有同名课表「{name}」；后续按名称匹配可能歧义，请优先用返回的 id。" : null,
            message = "课表已创建并保存。"
        })));
    }

    private static Task<ToolOutcome> UpdateClassPlanAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var plan = FindProfileClassPlan(context.Profile, JsonUtil.GetString(args, "plan"), out error);
        if (plan is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var hasName = HasProfileAdminArg(args, "name");
        var hasLayout = HasProfileAdminArg(args, "time_layout");
        var hasWeekDay = HasProfileAdminArg(args, "week_day");
        var hasDiv = HasProfileAdminArg(args, "week_count_div");
        var hasTotal = HasProfileAdminArg(args, "week_count_div_total");
        var hasGroup = HasProfileAdminArg(args, "group");
        var hasEnabled = HasProfileAdminArg(args, "enabled");
        var hasClasses = HasProfileAdminArg(args, "classes");
        if (!hasName && !hasLayout && !hasWeekDay && !hasDiv && !hasTotal && !hasGroup && !hasEnabled && !hasClasses)
        {
            return Task.FromResult(ToolOutcome.Fail("至少提供一个要修改的字段。"));
        }

        var newName = JsonUtil.GetString(args, "name")?.Trim();
        if (hasName && string.IsNullOrWhiteSpace(newName))
        {
            return Task.FromResult(ToolOutcome.Fail("name 不能为空。"));
        }

        var targetLayout = context.Profile.TimeLayouts.TryGetValue(plan.TimeLayoutId, out var currentLayout)
            ? currentLayout
            : plan.TimeLayout;
        if (hasLayout)
        {
            targetLayout = FindProfileTimeLayout(context.Profile, JsonUtil.GetString(args, "time_layout"), out error);
            if (targetLayout is null)
            {
                return Task.FromResult(ToolOutcome.Fail(error));
            }
        }

        if (targetLayout is null)
        {
            return Task.FromResult(ToolOutcome.Fail("课表当前的时间表不存在；请用 time_layout 指定一个有效时间表。"));
        }

        if (hasWeekDay)
        {
            var text = JsonUtil.GetString(args, "week_day");
            if (!TryParseProfileWeekDay(text, out _))
            {
                return Task.FromResult(ToolOutcome.Fail("week_day 非法；支持 0–6（0=周日、1=周一…6=周六）或 周日/周一…/sun/mon…。"));
            }
        }

        var newDiv = plan.TimeRule?.WeekCountDiv ?? 0;
        var newTotal = plan.TimeRule?.WeekCountDivTotal ?? 2;
        if (hasDiv && !TryReadProfileAdminInt(args, "week_count_div", out newDiv))
        {
            return Task.FromResult(ToolOutcome.Fail("week_count_div 必须是整数。"));
        }

        if (hasTotal && !TryReadProfileAdminInt(args, "week_count_div_total", out newTotal))
        {
            return Task.FromResult(ToolOutcome.Fail("week_count_div_total 必须是整数。"));
        }

        if (hasDiv || hasTotal)
        {
            if (newTotal < 1 || newDiv < 0 || newDiv > newTotal)
            {
                return Task.FromResult(ToolOutcome.Fail("多周轮换参数非法：要求 week_count_div_total >= 1 且 0 <= week_count_div <= week_count_div_total。"));
            }
        }

        Guid groupId = plan.AssociatedGroup;
        if (hasGroup)
        {
            if (!TryResolveProfileGroup(context.Profile, JsonUtil.GetString(args, "group"), out groupId, out error))
            {
                return Task.FromResult(ToolOutcome.Fail(error));
            }
        }

        List<Guid> subjectIds = null;
        if (hasClasses)
        {
            var expected = GetProfileClassCount(targetLayout);
            if (!TryReadProfileClassSubjects(args, context.Profile, expected, out subjectIds, out error))
            {
                return Task.FromResult(ToolOutcome.Fail(error));
            }
        }

        var targetLayoutId = context.Profile.TimeLayouts.FirstOrDefault(pair => ReferenceEquals(pair.Value, targetLayout)).Key;
        var oldLayoutId = plan.TimeLayoutId;
        if (!ExecuteProfileEdit(context, () =>
            {
                RefreshProfileWiring(context.Profile);
                if (hasName)
                {
                    plan.Name = newName;
                }

                if (hasWeekDay)
                {
                    TryParseProfileWeekDay(JsonUtil.GetString(args, "week_day"), out var weekDay);
                    plan.TimeRule ??= new TimeRule();
                    plan.TimeRule.WeekDay = weekDay;
                }

                if (hasDiv || hasTotal)
                {
                    plan.TimeRule ??= new TimeRule();
                    plan.TimeRule.WeekCountDiv = newDiv;
                    plan.TimeRule.WeekCountDivTotal = newTotal;
                }

                if (hasGroup)
                {
                    plan.AssociatedGroup = groupId;
                }

                if (hasEnabled)
                {
                    plan.IsEnabled = JsonUtil.GetBool(args, "enabled", plan.IsEnabled);
                }

                if (hasLayout && targetLayoutId != oldLayoutId)
                {
                    plan.TimeLayoutId = targetLayoutId;
                }

                if (hasClasses)
                {
                    ApplyProfileClassSubjects(plan, subjectIds);
                }
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            id = context.Profile.ClassPlans.FirstOrDefault(pair => ReferenceEquals(pair.Value, plan)).Key,
            name = plan.Name,
            timeLayoutId = plan.TimeLayoutId,
            timeLayout = targetLayout.Name,
            weekDay = plan.TimeRule?.WeekDay ?? 0,
            weekDayName = ProfileWeekDayName(plan.TimeRule?.WeekDay ?? 0),
            weekCountDiv = plan.TimeRule?.WeekCountDiv ?? 0,
            weekCountDivTotal = plan.TimeRule?.WeekCountDivTotal ?? 0,
            groupId = plan.AssociatedGroup,
            group = GetProfileGroupName(context.Profile, plan.AssociatedGroup),
            enabled = plan.IsEnabled,
            classCount = plan.Classes.Count,
            message = "课表已更新并保存。"
        })));
    }

    private static Task<ToolOutcome> DeleteClassPlanAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!JsonUtil.GetBool(args, "confirm", false))
        {
            return Task.FromResult(ToolOutcome.Fail("删除课表需要 confirm:true。"));
        }

        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var plan = FindProfileClassPlan(context.Profile, JsonUtil.GetString(args, "plan"), out error);
        if (plan is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var profile = context.Profile;
        var id = profile.ClassPlans.FirstOrDefault(pair => ReferenceEquals(pair.Value, plan)).Key;
        if (plan.IsOverlay)
        {
            return Task.FromResult(ToolOutcome.Fail("临时层/overlay 课表不能用此工具删除；请用 restore_class_plan 恢复原课表。"));
        }

        if (context.IsCurrent && ReferenceEquals(ClassIslandBridge.Lessons?.CurrentClassPlan, plan))
        {
            return Task.FromResult(ToolOutcome.Fail("这是当前正在使用的课表，不能删除。请先切换到其它课表或调整时间规则。"));
        }

        var references = new List<string>();
        if (profile.TempClassPlanId == id)
        {
            references.Add("TempClassPlanId");
        }

        if (profile.OverlayClassPlanId == id)
        {
            references.Add("OverlayClassPlanId");
        }

        var orderedDates = profile.OrderedSchedules
            .Where(pair => pair.Value is not null && pair.Value.ClassPlanId == id)
            .Select(pair => pair.Key.ToString("yyyy-MM-dd"))
            .ToList();
        if (orderedDates.Count > 0)
        {
            references.Add("OrderedSchedules: " + string.Join("、", orderedDates));
        }

        var overlaySources = profile.ClassPlans
            .Where(pair => pair.Value is not null && pair.Value.OverlaySourceId == id)
            .Select(pair => pair.Value.Name)
            .ToList();
        if (overlaySources.Count > 0)
        {
            references.Add("被临时层课表引用: " + string.Join("、", overlaySources));
        }

        if (references.Count > 0)
        {
            return Task.FromResult(ToolOutcome.Fail(
                $"课表「{plan.Name}」仍被引用，不能删除：{string.Join("；", references)}。请先处理引用。"));
        }

        if (!ExecuteProfileEdit(context, () =>
            {
                profile.ClassPlans.Remove(id);
                RefreshProfileWiring(profile);
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            deleted = plan.Name,
            id,
            message = "课表已删除。"
        })));
    }

    // ------------------------------------------------------------------
    // 科目、课表群与预定课表
    // ------------------------------------------------------------------

    private static Task<ToolOutcome> CreateSubjectAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var name = JsonUtil.GetString(args, "name")?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 name（科目名称）。"));
        }

        if (context.Profile.Subjects.Values.Any(subject =>
                subject is not null && string.Equals(subject.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(ToolOutcome.Fail($"科目「{name}」已存在。"));
        }

        var initial = JsonUtil.GetString(args, "initial");
        if (string.IsNullOrWhiteSpace(initial))
        {
            initial = StringInfo.GetNextTextElement(name);
        }

        var teacher = JsonUtil.GetString(args, "teacher_name") ?? string.Empty;
        var isOutdoor = JsonUtil.GetBool(args, "is_outdoor", false);
        var id = Guid.NewGuid();
        if (!ExecuteProfileEdit(context, () =>
            {
                context.Profile.Subjects[id] = new Subject
                {
                    Name = name,
                    Initial = initial,
                    TeacherName = teacher,
                    IsOutDoor = isOutdoor
                };
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            id,
            name,
            initial,
            teacherName = teacher,
            isOutDoor = isOutdoor,
            message = "科目已创建并保存。"
        })));
    }

    private static Task<ToolOutcome> UpdateSubjectAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var subject = FindProfileSubject(context.Profile, JsonUtil.GetString(args, "subject"), out error);
        if (subject is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var hasName = HasProfileAdminArg(args, "name");
        var hasInitial = HasProfileAdminArg(args, "initial");
        var hasTeacher = HasProfileAdminArg(args, "teacher_name");
        var hasOutdoor = HasProfileAdminArg(args, "is_outdoor");
        if (!hasName && !hasInitial && !hasTeacher && !hasOutdoor)
        {
            return Task.FromResult(ToolOutcome.Fail("至少提供一个要修改的字段（name/initial/teacher_name/is_outdoor）。"));
        }

        var id = context.Profile.Subjects.FirstOrDefault(pair => ReferenceEquals(pair.Value, subject)).Key;
        var newName = JsonUtil.GetString(args, "name")?.Trim();
        if (hasName)
        {
            if (string.IsNullOrWhiteSpace(newName))
            {
                return Task.FromResult(ToolOutcome.Fail("name 不能为空。"));
            }

            if (context.Profile.Subjects.Any(pair =>
                    pair.Key != id && pair.Value is not null &&
                    string.Equals(pair.Value.Name, newName, StringComparison.OrdinalIgnoreCase)))
            {
                return Task.FromResult(ToolOutcome.Fail($"科目「{newName}」已存在。"));
            }
        }

        if (!ExecuteProfileEdit(context, () =>
            {
                if (hasName)
                {
                    subject.Name = newName;
                }

                if (hasInitial)
                {
                    subject.Initial = JsonUtil.GetString(args, "initial") ?? string.Empty;
                }

                if (hasTeacher)
                {
                    subject.TeacherName = JsonUtil.GetString(args, "teacher_name") ?? string.Empty;
                }

                if (hasOutdoor)
                {
                    subject.IsOutDoor = JsonUtil.GetBool(args, "is_outdoor", subject.IsOutDoor);
                }
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            id,
            name = subject.Name,
            initial = subject.Initial,
            teacherName = subject.TeacherName,
            isOutDoor = subject.IsOutDoor,
            message = "科目已更新并保存。"
        })));
    }

    private static Task<ToolOutcome> DeleteSubjectAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!JsonUtil.GetBool(args, "confirm", false))
        {
            return Task.FromResult(ToolOutcome.Fail("删除科目需要 confirm:true。"));
        }

        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var subject = FindProfileSubject(context.Profile, JsonUtil.GetString(args, "subject"), out error);
        if (subject is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var profile = context.Profile;
        var id = profile.Subjects.FirstOrDefault(pair => ReferenceEquals(pair.Value, subject)).Key;
        var references = new List<string>();
        foreach (var plan in profile.ClassPlans.Values.Where(plan => plan is not null))
        {
            for (var i = 0; i < plan.Classes.Count; i++)
            {
                if (plan.Classes[i]?.SubjectId == id)
                {
                    references.Add($"课表「{plan.Name}」第 {i + 1} 节");
                }
            }
        }

        foreach (var pair in profile.TimeLayouts)
        {
            var layout = pair.Value;
            if (layout is null)
            {
                continue;
            }

            for (var i = 0; i < layout.Layouts.Count; i++)
            {
                if (layout.Layouts[i]?.DefaultClassId == id)
                {
                    references.Add($"时间表「{layout.Name}」第 {i + 1} 个时间点（{ProfileTimeText(layout.Layouts[i].StartTime)}–{ProfileTimeText(layout.Layouts[i].EndTime)}）");
                }
            }
        }

        if (references.Count > 0)
        {
            var samples = references.Take(8).ToList();
            var suffix = references.Count > samples.Count ? $" 等 {references.Count} 处" : string.Empty;
            return Task.FromResult(ToolOutcome.Fail(
                $"科目「{subject.Name}」仍被引用，不能删除：{string.Join("；", samples)}{suffix}。请先改用其它科目。"));
        }

        if (!ExecuteProfileEdit(context, () => profile.Subjects.Remove(id), out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            deleted = subject.Name,
            id,
            message = "科目已删除。"
        })));
    }

    private static Task<ToolOutcome> CreateClassPlanGroupAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var name = JsonUtil.GetString(args, "name")?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 name（课表群名称）。"));
        }

        if (context.Profile.ClassPlanGroups.Values.Any(group =>
                group is not null && string.Equals(group.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(ToolOutcome.Fail($"课表群「{name}」已存在。"));
        }

        var select = JsonUtil.GetBool(args, "select", false);
        var id = Guid.NewGuid();
        if (!ExecuteProfileEdit(context, () =>
            {
                context.Profile.ClassPlanGroups[id] = new ClassPlanGroup { Name = name, IsGlobal = false };
                if (select)
                {
                    context.Profile.SelectedClassPlanGroupId = id;
                }
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            id,
            name,
            selected = select || context.Profile.SelectedClassPlanGroupId == id,
            message = "课表群已创建并保存。"
        })));
    }

    private static Task<ToolOutcome> UpdateClassPlanGroupAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        if (!TryResolveProfileGroup(context.Profile, JsonUtil.GetString(args, "group"), out var groupId, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var name = JsonUtil.GetString(args, "name")?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 name（新的课表群名称）。"));
        }

        if (context.Profile.ClassPlanGroups.Any(pair =>
                pair.Key != groupId && pair.Value is not null &&
                string.Equals(pair.Value.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(ToolOutcome.Fail($"课表群「{name}」已存在。"));
        }

        if (!ExecuteProfileEdit(context, () =>
            {
                if (context.Profile.ClassPlanGroups.TryGetValue(groupId, out var group) && group is not null)
                {
                    group.Name = name;
                }
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            id = groupId,
            name,
            message = "课表群已重命名。"
        })));
    }

    private static Task<ToolOutcome> DeleteClassPlanGroupAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!JsonUtil.GetBool(args, "confirm", false))
        {
            return Task.FromResult(ToolOutcome.Fail("删除课表群需要 confirm:true。"));
        }

        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        if (!TryResolveProfileGroup(context.Profile, JsonUtil.GetString(args, "group"), out var groupId, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var profile = context.Profile;
        var group = profile.ClassPlanGroups.TryGetValue(groupId, out var found) ? found : null;
        var groupName = group?.Name ?? groupId.ToString();
        if (groupId == ClassPlanGroup.DefaultGroupGuid || groupId == ClassPlanGroup.GlobalGroupGuid || group?.IsGlobal == true)
        {
            return Task.FromResult(ToolOutcome.Fail("默认课表群和全局课表群不能删除。"));
        }

        if (profile.SelectedClassPlanGroupId == groupId)
        {
            return Task.FromResult(ToolOutcome.Fail("该课表群是当前选中的课表群，不能删除。请先切换到其它课表群。"));
        }

        if (profile.TempClassPlanGroupId == groupId)
        {
            return Task.FromResult(ToolOutcome.Fail("该课表群是当前临时课表群，不能删除。"));
        }

        var users = profile.ClassPlans
            .Where(pair => pair.Value is not null && pair.Value.AssociatedGroup == groupId)
            .Select(pair => pair.Value.Name)
            .ToList();
        if (users.Count > 0)
        {
            return Task.FromResult(ToolOutcome.Fail(
                $"课表群「{groupName}」仍被课表使用，不能删除：{string.Join("、", users)}。"));
        }

        if (!ExecuteProfileEdit(context, () => profile.ClassPlanGroups.Remove(groupId), out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            deleted = groupName,
            id = groupId,
            message = "课表群已删除。"
        })));
    }

    private static Task<ToolOutcome> SetOrderedClassPlanAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var dateText = JsonUtil.GetString(args, "date");
        if (!TryParseProfileDate(dateText, out var date))
        {
            return Task.FromResult(ToolOutcome.Fail("date 非法；请使用 yyyy-MM-dd，例如 2026-12-18。"));
        }

        var plan = FindProfileClassPlan(context.Profile, JsonUtil.GetString(args, "plan"), out error);
        if (plan is null)
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var profile = context.Profile;
        var planId = profile.ClassPlans.FirstOrDefault(pair => ReferenceEquals(pair.Value, plan)).Key;
        var previous = new List<string>();
        var removed = false;
        if (!ExecuteProfileEdit(context, () =>
            {
                var existingKeys = profile.OrderedSchedules.Keys.Where(key => key.Date == date).ToList();
                foreach (var key in existingKeys)
                {
                    if (profile.OrderedSchedules.TryGetValue(key, out var old) && old is not null &&
                        profile.ClassPlans.TryGetValue(old.ClassPlanId, out var oldPlan))
                    {
                        previous.Add(oldPlan?.Name ?? old.ClassPlanId.ToString());
                    }

                    profile.OrderedSchedules.Remove(key);
                    removed = true;
                }

                profile.OrderedSchedules[date] = new OrderedSchedule { ClassPlanId = planId };
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            date = date.ToString("yyyy-MM-dd"),
            classPlanId = planId,
            classPlan = plan.Name,
            previousClassPlans = previous,
            replaced = removed,
            weekDayMatches = plan.TimeRule is not null && plan.TimeRule.WeekDay == (int)date.DayOfWeek,
            warning = date < DateTime.Today ? "该日期已过去，ClassIsland 可能会自动清理过期预定。" : null,
            message = "已设置预定课表。"
        })));
    }

    private static Task<ToolOutcome> RemoveOrderedClassPlanAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var dateText = JsonUtil.GetString(args, "date");
        if (!TryParseProfileDate(dateText, out var date))
        {
            return Task.FromResult(ToolOutcome.Fail("date 非法；请使用 yyyy-MM-dd，例如 2026-12-18。"));
        }

        var profile = context.Profile;
        var keys = profile.OrderedSchedules.Keys.Where(key => key.Date == date).ToList();
        if (keys.Count == 0)
        {
            var existing = profile.OrderedSchedules.Keys
                .OrderBy(key => key)
                .Select(key => key.ToString("yyyy-MM-dd"))
                .ToList();
            return Task.FromResult(ToolOutcome.Fail(
                $"该日期没有预定课表。已有预定：{(existing.Count == 0 ? "（无）" : string.Join("、", existing))}"));
        }

        var removedNames = new List<string>();
        foreach (var key in keys)
        {
            if (profile.OrderedSchedules.TryGetValue(key, out var old) && old is not null &&
                profile.ClassPlans.TryGetValue(old.ClassPlanId, out var oldPlan))
            {
                removedNames.Add(oldPlan?.Name ?? old.ClassPlanId.ToString());
            }
        }

        if (!ExecuteProfileEdit(context, () =>
            {
                foreach (var key in keys)
                {
                    profile.OrderedSchedules.Remove(key);
                }
            }, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            date = date.ToString("yyyy-MM-dd"),
            removed = removedNames,
            message = "已移除该日期的预定课表。"
        })));
    }
}
