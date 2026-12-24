using System.Reflection;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared.Models.Automation;

namespace AIIsland.Agent.Infrastructure;

/// <summary>
/// 直接运行一个 SuperAutoIsland 项目。供“立即执行一次”工具和定时任务调度器共用，
/// 通过 ClassIsland 行动服务执行，保证项目里的提醒 / 语音 / 其他行动照常生效。
/// </summary>
internal static class SuperAutoIslandRunner
{
    public static async Task<(bool Success, string Error)> RunProjectAsync(
        Guid projectId, string actionSetName, CancellationToken cancellationToken)
    {
        var projects = SuperAutoIslandBridge.ListProjects();
        if (!projects.Success)
        {
            return (false, projects.Error);
        }

        var project = projects.Projects.FirstOrDefault(item => item.Id == projectId);
        if (project is null)
        {
            return (false,
                $"找不到 SuperAutoIsland 项目 {projectId:D}（可能已被删除，或 SuperAutoIsland 未加载）。");
        }

        if (!project.Runnable || string.IsNullOrWhiteSpace(project.ActionId))
        {
            return (false, $"SuperAutoIsland 项目「{project.Name}」不能直接运行：{project.Note}");
        }

        if (!IActionService.ActionInfos.TryGetValue(project.ActionId, out _))
        {
            return (false,
                $"当前 ClassIsland 未注册行动 {project.ActionId}，可能需要重启 ClassIsland 或检查 SuperAutoIsland 版本。");
        }

        try
        {
            return await RunOnUiThreadAsync(() =>
                RunProjectCoreAsync(project, actionSetName, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static async Task<(bool Success, string Error)> RunProjectCoreAsync(
        SuperAutoIslandBridge.ProjectInfo project, string actionSetName, CancellationToken cancellationToken)
    {
        var actionService = ClassIslandBridge.Actions;
        if (actionService is null)
        {
            return (false, "ClassIsland 行动服务尚未就绪。");
        }

        var actionItem = new ActionItem
        {
            Id = project.ActionId,
            IsRevertEnabled = false
        };
        if (ActionBase.GetInstance(actionItem) is null)
        {
            return (false, $"无法解析行动 {project.ActionId}。");
        }

        if (actionItem.Settings is null)
        {
            return (false, $"行动 {project.ActionId} 没有可用的设置对象。");
        }

        var projectGuidProperty = actionItem.Settings.GetType()
            .GetProperty("ProjectGuid", BindingFlags.Public | BindingFlags.Instance);
        if (projectGuidProperty is null || !projectGuidProperty.CanWrite)
        {
            return (false, $"行动 {project.ActionId} 的设置中找不到 ProjectGuid。");
        }

        projectGuidProperty.SetValue(actionItem.Settings, project.Id);

        var actionSet = new ActionSet
        {
            Name = string.IsNullOrWhiteSpace(actionSetName) ? "AIIsland Agent 行动" : actionSetName,
            IsRevertEnabled = false
        };
        actionSet.ActionItems.Add(actionItem);

        try
        {
            await actionService.InvokeActionSetAsync(actionSet).WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try
            {
                await actionService.InterruptActionSetAsync(actionSet);
            }
            catch
            {
                // 中断失败不影响取消流程。
            }

            throw;
        }

        if (!string.IsNullOrWhiteSpace(actionItem.Exception))
        {
            return (false, actionItem.Exception);
        }

        return (true, null);
    }

    private static async Task<T> RunOnUiThreadAsync<T>(Func<Task<T>> action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            return await action();
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                completion.TrySetResult(await action());
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });

        return await completion.Task;
    }
}
