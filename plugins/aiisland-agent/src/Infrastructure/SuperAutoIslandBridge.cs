using System.Collections;
using System.Reflection;
using System.Runtime.Loader;

namespace AIIsland.Agent.Infrastructure;

/// <summary>
/// 通过反射调用已加载的 SuperAutoIsland 插件项目接口，避免对另一个插件的程序集形成编译期依赖。
/// 兼容安装了项目的旧版 SuperAutoIsland（Blockly 项目）和带 JavaScriptAction 的新版。
/// </summary>
internal static class SuperAutoIslandBridge
{
    private const string AssemblyName = "SuperAutoIsland";
    private const string ManagerTypeName = "SuperAutoIsland.Services.ProjectsConfigManager";
    private const string GlobalConstantsTypeName = "SuperAutoIsland.Shared.GlobalConstants";
    private const string ProjectsTypeName = "SuperAutoIsland.Enums.ProjectsType";

    public sealed record ProjectInfo(Guid Id, string Name, string Type, string ActionId, bool Runnable, string Note);

    public sealed record ProjectListResult(bool Success, List<ProjectInfo> Projects, string Error);

    public sealed record CreateProjectResult(bool Success, ProjectInfo Project, string Error);

    public static string GetVersion()
    {
        return TryGetAssembly(out var assembly)
            ? assembly.GetName().Version?.ToString() ?? "未知"
            : "未加载";
    }

    public static ProjectListResult ListProjects()
    {
        try
        {
            return UiThread.Invoke(ListProjectsCore);
        }
        catch (Exception ex)
        {
            return new ProjectListResult(false, new List<ProjectInfo>(), Unwrap(ex));
        }
    }

    public static CreateProjectResult CreateJavaScriptProject(string name, string code)
    {
        try
        {
            return UiThread.Invoke(() => CreateJavaScriptProjectCore(name, code));
        }
        catch (Exception ex)
        {
            return new CreateProjectResult(false, null, Unwrap(ex));
        }
    }

    /// <summary>删除一个 SuperAutoIsland 项目及其脚本文件（仅用于内部清理，不作为模型工具暴露）。</summary>
    public static (bool Success, string Error) DeleteProject(Guid id)
    {
        try
        {
            return UiThread.Invoke(() => DeleteProjectCore(id));
        }
        catch (Exception ex)
        {
            return (false, Unwrap(ex));
        }
    }

    private static ProjectListResult ListProjectsCore()
    {
        if (!TryResolve(out var state, out var error))
        {
            return new ProjectListResult(false, new List<ProjectInfo>(), error);
        }

        var result = new List<ProjectInfo>();
        foreach (var project in state.Projects)
        {
            try
            {
                result.Add(DescribeProject(project, state.ProjectsType));
            }
            catch (Exception ex)
            {
                return new ProjectListResult(false, result, "读取 SuperAutoIsland 项目失败：" + Unwrap(ex));
            }
        }

        return new ProjectListResult(true, result, null);
    }

    private static CreateProjectResult CreateJavaScriptProjectCore(string name, string code)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return new CreateProjectResult(false, null, "缺少项目名称。");
        }

        name = name.Trim();
        if (name.Length > 80)
        {
            return new CreateProjectResult(false, null, "项目名称过长（最多 80 个字符）。");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return new CreateProjectResult(false, null, "缺少要保存的 JavaScript 代码。");
        }

        if (code.Length > 200_000)
        {
            return new CreateProjectResult(false, null, "JavaScript 代码过长（最多 20 万字符）。");
        }

        if (!TryResolve(out var state, out var error))
        {
            return new CreateProjectResult(false, null, error);
        }

        try
        {
            var existing = state.Projects.Cast<object>()
                .Select(project => project.GetType().GetProperty("Name")?.GetValue(project) as string)
                .FirstOrDefault(existingName =>
                    string.Equals(existingName?.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                return new CreateProjectResult(false, null,
                    $"SuperAutoIsland 已存在同名项目「{name}」。请换一个名称，或先在 SuperAutoIsland 中处理旧项目。");
            }

            var isJavaScriptProject = Enum.GetNames(state.ProjectsType)
                .Any(typeName => string.Equals(typeName, "JavaScriptAction", StringComparison.OrdinalIgnoreCase));
            var typeName = isJavaScriptProject ? "JavaScriptAction" : "BlocklyAction";
            var typeValue = Enum.Parse(state.ProjectsType, typeName);

            var create = state.Manager.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(method =>
                    method.Name == "CreateProject" &&
                    method.GetParameters().Length == 2 &&
                    method.GetParameters()[0].ParameterType == state.ProjectsType);
            if (create is null)
            {
                return new CreateProjectResult(false, null,
                    "当前 SuperAutoIsland 版本不提供 ProjectsConfigManager.CreateProject 接口。");
            }

            var project = create.Invoke(null, new object[] { typeValue, name });
            if (project is null)
            {
                return new CreateProjectResult(false, null, "SuperAutoIsland 没有返回新创建的项目。");
            }

            project.GetType().GetProperty("Name")?.SetValue(project, name);

            string storedCode;
            if (isJavaScriptProject)
            {
                var save = state.Manager.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(method =>
                        method.Name == "SaveJavaScriptProject" &&
                        method.GetParameters().Length == 2);
                if (save is null)
                {
                    return new CreateProjectResult(false, null,
                        "当前 SuperAutoIsland 版本不提供 SaveJavaScriptProject 接口。");
                }

                storedCode = code;
                save.Invoke(null, new object[] { project, storedCode });
            }
            else
            {
                var save = state.Manager.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(method =>
                        method.Name == "SaveBlocklyProject" &&
                        method.GetParameters().Length == 3);
                if (save is null)
                {
                    return new CreateProjectResult(false, null,
                        "当前 SuperAutoIsland 版本不提供 SaveBlocklyProject 接口。");
                }

                // 旧版 SuperAutoIsland 没有独立 JavaScript 项目，用空 Blockly 工作区承载生成的 JS。
                // 前端生成的 Blockly 代码本身包在 async IIFE 里，这里保持一致，运行时直接执行 .js。
                storedCode = "(async () => {\n" + code.TrimEnd() + "\n})();\n";
                save.Invoke(null, new object[] { project, "{}", storedCode });
            }

            // ProjectConfigHandler 订阅了项目集合变更，会即时保存；这里再显式保存一次，确保 Projects.json 落盘。
            var saveConfig = state.ConfigHandler.GetType()
                .GetMethod("Save", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            saveConfig?.Invoke(state.ConfigHandler, null);

            var id = (Guid)(project.GetType().GetProperty("Id")?.GetValue(project) ?? Guid.Empty);
            var verified = VerifyProject(state, project, id, name, storedCode, out var verifyError);
            if (!verified)
            {
                return new CreateProjectResult(false, null, verifyError);
            }

            return new CreateProjectResult(true, DescribeProject(project, state.ProjectsType), null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            return new CreateProjectResult(false, null, "SuperAutoIsland 创建项目失败：" + ex.InnerException.Message);
        }
        catch (Exception ex)
        {
            return new CreateProjectResult(false, null, "SuperAutoIsland 创建项目失败：" + ex.Message);
        }
    }

    private static (bool Success, string Error) DeleteProjectCore(Guid id)
    {
        if (!TryResolve(out var state, out var error))
        {
            return (false, error);
        }

        var project = state.Projects.Cast<object>().FirstOrDefault(item =>
            (Guid)(item.GetType().GetProperty("Id")?.GetValue(item) ?? Guid.Empty) == id);
        if (project is null)
        {
            return (false, "找不到 SuperAutoIsland 项目 " + id.ToString("D"));
        }

        var typeName = Enum.GetName(state.ProjectsType, project.GetType().GetProperty("Type")?.GetValue(project)) ?? "";
        var jsId = project.GetType().GetProperty("JsId")?.GetValue(project) as string;

        var delete = state.Manager.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(method => method.Name == "DeleteProject" && method.GetParameters().Length == 1);
        if (delete is null)
        {
            return (false, "当前 SuperAutoIsland 版本不提供 DeleteProject 接口。");
        }

        try
        {
            delete.Invoke(null, new[] { project });
            var save = state.ConfigHandler.GetType()
                .GetMethod("Save", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            save?.Invoke(state.ConfigHandler, null);
        }
        catch (Exception ex)
        {
            return (false, "删除 SuperAutoIsland 项目失败：" + Unwrap(ex));
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(state.ConfigFolder))
            {
                if (typeName == "BlocklyAction")
                {
                    File.Delete(Path.Combine(state.ConfigFolder, "Projects", id.ToString("D") + ".js"));
                    File.Delete(Path.Combine(state.ConfigFolder, "Projects", id.ToString("D") + ".workspace.json"));
                }
                else if (typeName == "JavaScriptAction" && !string.IsNullOrWhiteSpace(jsId))
                {
                    File.Delete(Path.Combine(state.ConfigFolder, "Scripts", jsId + ".js"));
                }
            }
        }
        catch
        {
            // 文件清理失败不影响项目配置删除。
        }

        return (true, null);
    }

    private static bool VerifyProject(
        SaiState state, object project, Guid id, string name, string expectedCode, out string error)
    {
        error = null;
        try
        {
            var listed = ListProjectsCore();
            if (!listed.Success)
            {
                error = "创建后无法重新读取 SuperAutoIsland 项目列表：" + listed.Error;
                return false;
            }

            var match = listed.Projects.FirstOrDefault(item => item.Id == id);
            if (match is null)
            {
                error = "项目已创建，但 SuperAutoIsland 的项目列表里找不到它。";
                return false;
            }

            if (!string.Equals(match.Name, name, StringComparison.Ordinal))
            {
                error = $"项目已创建，但名称校验失败（期望「{name}」，实际「{match.Name}」）。";
                return false;
            }

            var typeName = Enum.GetName(state.ProjectsType, project.GetType().GetProperty("Type")?.GetValue(project));
            var loadMethodName = string.Equals(typeName, "JavaScriptAction", StringComparison.OrdinalIgnoreCase)
                ? "LoadJavaScriptProjectJs"
                : "LoadBlocklyProjectJs";
            var load = state.Manager.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(method =>
                    method.Name == loadMethodName &&
                    method.GetParameters().Length == 1);
            if (load is null)
            {
                // 没有读取接口的版本只能依赖 Save 方法的正常返回。
                return true;
            }

            var loaded = load.Invoke(null, new object[] { project }) as string;
            if (!string.Equals(loaded, expectedCode, StringComparison.Ordinal))
            {
                error = "项目文件已写入，但重新读取的代码与保存内容不一致，任务可能无法按预期运行。";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = "校验新项目失败：" + Unwrap(ex);
            return false;
        }
    }

    private static ProjectInfo DescribeProject(object project, Type projectsType)
    {
        var id = (Guid)(project.GetType().GetProperty("Id")?.GetValue(project) ?? Guid.Empty);
        var name = project.GetType().GetProperty("Name")?.GetValue(project) as string ?? "（未命名）";
        var typeValue = project.GetType().GetProperty("Type")?.GetValue(project);
        var typeName = typeValue is null
            ? "Unknown"
            : Enum.GetName(projectsType, typeValue) ?? typeValue.ToString() ?? "Unknown";

        return typeName switch
        {
            "BlocklyAction" => new ProjectInfo(id, name, typeName, "sai.actions.runBlockly", true,
                "Blockly 项目；在旧版 SuperAutoIsland 中可能由保存的 JavaScript 驱动。"),
            "JavaScriptAction" => new ProjectInfo(id, name, typeName, "sai.actions.runJavaScript", true,
                "JavaScript 行动项目。"),
            "CiActionSet" => new ProjectInfo(id, name, typeName, "sai.actions.runActionSet", true,
                "可复用的行动组项目。"),
            "CiRuleset" => new ProjectInfo(id, name, typeName, string.Empty, false,
                "规则集只能用于条件判断，不能直接作为定时任务执行。"),
            _ => new ProjectInfo(id, name, typeName, string.Empty, false, "未知项目类型。")
        };
    }

    private static bool TryResolve(out SaiState state, out string error)
    {
        state = null;
        error = null;

        if (!TryGetAssembly(out var assembly))
        {
            error = "SuperAutoIsland 插件未加载（未安装、被禁用，或尚未完成启动）。";
            return false;
        }

        var globalType = assembly.GetType(GlobalConstantsTypeName, throwOnError: false);
        var configsType = globalType?.GetNestedType("Configs", BindingFlags.Public | BindingFlags.Static);
        var configHandler = GetStaticMember(configsType, "ProjectConfig");
        if (configHandler is null)
        {
            error = "SuperAutoIsland 项目配置尚未初始化。";
            return false;
        }

        var data = configHandler.GetType().GetProperty("Data", BindingFlags.Public | BindingFlags.Instance)?.GetValue(configHandler);
        var projects = data?.GetType().GetProperty("Projects", BindingFlags.Public | BindingFlags.Instance)?.GetValue(data) as IEnumerable;
        var manager = assembly.GetType(ManagerTypeName, throwOnError: false);
        var projectsType = assembly.GetType(ProjectsTypeName, throwOnError: false);
        if (projects is null || manager is null || projectsType is null)
        {
            error = "当前 SuperAutoIsland 版本的项目接口结构不受支持。";
            return false;
        }

        var pluginConfigFolder = globalType?.GetProperty("PluginConfigFolder", BindingFlags.Public | BindingFlags.Static)
            ?.GetValue(null) as string;
        state = new SaiState(assembly, configHandler, projects, manager, projectsType, pluginConfigFolder);
        return true;
    }

    private static object GetStaticMember(Type type, string name)
    {
        if (type is null)
        {
            return null;
        }

        var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
        if (property is not null)
        {
            return property.GetValue(null);
        }

        return type.GetField(name, BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
    }

    internal static bool TryGetAssembly(out Assembly assembly)
    {
        assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(candidate =>
            string.Equals(candidate.GetName().Name, AssemblyName, StringComparison.OrdinalIgnoreCase));
        if (assembly is not null)
        {
            return true;
        }

        foreach (var context in AssemblyLoadContext.All)
        {
            try
            {
                assembly = context.Assemblies.FirstOrDefault(candidate =>
                    string.Equals(candidate.GetName().Name, AssemblyName, StringComparison.OrdinalIgnoreCase));
                if (assembly is not null)
                {
                    return true;
                }
            }
            catch
            {
                // 某个 ALC 可能无法枚举，继续找。
            }
        }

        return false;
    }

    private static string Unwrap(Exception exception)
    {
        while (exception is TargetInvocationException { InnerException: not null } targetInvocation)
        {
            exception = targetInvocation.InnerException;
        }

        return exception.Message;
    }

    private sealed record SaiState(
        Assembly Assembly,
        object ConfigHandler,
        IEnumerable Projects,
        Type Manager,
        Type ProjectsType,
        string ConfigFolder);
}
