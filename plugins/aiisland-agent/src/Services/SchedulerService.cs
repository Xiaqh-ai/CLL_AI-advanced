using AIIsland.Agent.Agent;
using AIIsland.Agent.Automation;
using AIIsland.Agent.Infrastructure;
using Avalonia.Threading;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIIsland.Agent.Services;

/// <summary>
/// 定时任务调度器。
/// 启动后每隔 <see cref="TickInterval"/> 检查一次任务，到点的任务通过
/// <see cref="Dispatcher.UIThread"/> 回到 UI 线程，再交给 <see cref="AgentService"/> 执行，
/// 避免后台线程直接访问 ClassIsland 的课程 / 提醒 / 语音服务。
/// 执行结果用 ClassIsland 原生提醒展示；所有异常都只写日志，不会让进程崩溃。
/// </summary>
public sealed class SchedulerService : IHostedService, IDisposable
{
    /// <summary>检查间隔（秒）。任务触发精度为分钟，30 秒足够。</summary>
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);

    /// <summary>迟到窗口：ClassIsland 卡顿或机器休眠后，仍补上最近两分钟内到点的任务。</summary>
    private static readonly TimeSpan DueWindow = TimeSpan.FromMinutes(2);

    /// <summary>单个任务的最长执行时间，避免 AI 卡住时永久占用任务。</summary>
    private static readonly TimeSpan JobTimeout = TimeSpan.FromMinutes(3);

    private readonly ScheduleStore _store;
    private readonly AgentService _agent;
    private readonly ILogger<SchedulerService> _logger;

    /// <summary>正在执行的任务 id，保证同一任务不会并发执行。</summary>
    private readonly object _runningGate = new();
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>已经提示过 when 非法的任务 id，避免每轮检查都刷日志。</summary>
    private readonly HashSet<string> _warnedInvalidJobs = new(StringComparer.OrdinalIgnoreCase);

    private System.Threading.Timer _timer;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private int _checking;
    private bool _disposed;

    public SchedulerService(ScheduleStore store, AgentService agent, ILogger<SchedulerService> logger)
    {
        _store = store;
        _agent = agent;
        _logger = logger;
        Current = this;
    }

    /// <summary>当前实例（插件内单例）。</summary>
    public static SchedulerService Current { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        _logger.LogInformation(
            "AIIsland Agent 定时任务调度器已启动，每 {Interval} 秒检查一次",
            TickInterval.TotalSeconds);

        // 立即检查一次，之后按固定间隔检查；计时器回调在线程池线程运行。
        _timer = new System.Threading.Timer(OnTimer, null, TimeSpan.Zero, TickInterval);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        // 取消正在执行的任务，避免关机/禁用插件时还挂着 AI 请求。
        try
        {
            _lifetimeCts.Cancel();
        }
        catch
        {
            // 已取消或已释放时忽略。
        }

        var timer = Interlocked.Exchange(ref _timer, null);
        if (timer is null)
        {
            return Task.CompletedTask;
        }

        timer.Dispose();
        _logger.LogInformation("AIIsland Agent 定时任务调度器已停止");
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _disposed = true;
        try
        {
            _lifetimeCts.Cancel();
            _lifetimeCts.Dispose();
        }
        catch
        {
            // 忽略重复释放。
        }

        var timer = Interlocked.Exchange(ref _timer, null);
        timer?.Dispose();
    }

    private void OnTimer(object state)
    {
        if (_disposed)
        {
            return;
        }

        // 上一轮检查还没结束就跳过这一轮，避免同一时刻重复触发。
        if (Interlocked.CompareExchange(ref _checking, 1, 0) != 0)
        {
            return;
        }

        try
        {
            CheckDueJobs();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查定时任务时发生异常");
        }
        finally
        {
            Interlocked.Exchange(ref _checking, 0);
        }
    }

    private void CheckDueJobs()
    {
        var now = DateTime.Now;

        foreach (var job in _store.Items)
        {
            try
            {
                if (job is null || !job.Enabled)
                {
                    continue;
                }

                // 全局禁用 CASL 时，时间任务不进入 due 流程；重新启用后按调度规则继续。
                if (job.RunsCaslScript && !CaslFeatureState.IsEnabled)
                {
                    continue;
                }

                var spec = job.Spec;
                if (spec is null)
                {
                    if (_warnedInvalidJobs.Add(job.Id))
                    {
                        _logger.LogWarning(
                            "定时任务「{Name}」的 when 表达式「{When}」无法解析，已跳过",
                            job.Name,
                            job.When);
                    }

                    continue;
                }

                if (!spec.TryGetDue(now, job.LastRunAt, DueWindow, out var occurrence))
                {
                    continue;
                }

                if (!TryBeginRun(job))
                {
                    continue;
                }

                _logger.LogInformation(
                    "定时任务「{Name}」到点（{Occurrence:yyyy-MM-dd HH:mm}），开始执行",
                    job.Name,
                    occurrence);

                Dispatch(job);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "处理定时任务「{Name}」时发生异常", job?.Name);
            }
        }
    }

    /// <summary>把任务派发到 UI 线程执行；派发失败时也要记账，避免每轮检查反复重试。</summary>
    private void Dispatch(ScheduleJob job)
    {
        try
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                _ = RunJobAsync(job);
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                _ = RunJobAsync(job);
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "无法把定时任务「{Name}」派发到 UI 线程", job.Name);
            _store.MarkRun(job.Id);
            EndRun(job);
        }
    }

    /// <summary>
    /// 在 UI 线程上执行任务。本方法内部吞掉全部异常，绝不向外抛出。
    /// </summary>
    private async Task RunJobAsync(ScheduleJob job)
    {
        var title = string.IsNullOrWhiteSpace(job.Name) ? "AIIsland Agent 定时任务" : job.Name;
        // 只有真正跑完（成功/失败/异常）才记账；超时或关停取消不写 LastRunAt，
        // 否则一次性任务会在没执行的情况下被停用。
        var executed = false;

        try
        {
            // 定时任务的结果由调度器自己用一条提醒展示，避免与“回答后弹提醒/播报”重复。
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            cts.CancelAfter(JobTimeout);

            if (job.RunsSaiProject)
            {
                var saiResult = await RunSaiProjectAsync(job, cts.Token);
                executed = true;
                if (saiResult.Success)
                {
                    _logger.LogInformation(
                        "定时运行 SuperAutoIsland 项目「{Project}」成功（任务「{Name}」）",
                        job.ProjectName,
                        title);
                }
                else
                {
                    var error = string.IsNullOrWhiteSpace(saiResult.Error) ? "未知错误" : saiResult.Error;
                    _logger.LogWarning(
                        "定时运行 SuperAutoIsland 项目「{Project}」失败（任务「{Name}」）：{Error}",
                        job.ProjectName,
                        title,
                        error);
                    Notify(title, "SuperAutoIsland 项目执行失败：" + Truncate(error, 300), false);
                }

                return;
            }

            if (job.RunsCaslScript)
            {
                if (!CaslFeatureState.IsEnabled)
                {
                    _logger.LogInformation("CASL 全局开关已关闭，跳过定时任务「{Name}」", title);
                    executed = true;
                    return;
                }

                var caslResult = await CaslInterpreter.RunAsync(job.CaslSource, cts.Token);
                executed = true;
                if (caslResult.Success)
                {
                    _logger.LogInformation(
                        "定时运行 CASL 自动化「{Name}」成功（{Steps} 步，{Actions} 个行动，{Rules} 次规则判断）",
                        title,
                        caslResult.Steps,
                        caslResult.ActionCalls,
                        caslResult.RuleCalls);
                }
                else
                {
                    var error = string.IsNullOrWhiteSpace(caslResult.Error) ? "未知错误" : caslResult.Error;
                    _logger.LogWarning(
                        "定时运行 CASL 自动化「{Name}」失败：{Error}",
                        title,
                        error);
                    Notify(title, "CASL 自动化执行失败：" + Truncate(error, 300), false);
                }

                return;
            }

            var result = await _agent.RunAsync(job.Instruction, null, cts.Token, suppressAutoOutput: true);
            executed = true;

            if (result is null)
            {
                Notify(title, "定时任务执行失败：AI 没有返回结果。", false);
                return;
            }

            if (result.Success)
            {
                _logger.LogInformation(
                    "定时任务「{Name}」执行成功，耗时 {Duration} 毫秒",
                    title,
                    result.DurationMs);

                var body = string.IsNullOrWhiteSpace(result.Answer) ? "定时任务已完成。" : result.Answer;
                Notify(title, body, job.Speak);
            }
            else
            {
                var error = string.IsNullOrWhiteSpace(result.Error) ? "未知错误" : result.Error;
                _logger.LogWarning("定时任务「{Name}」执行失败：{Error}", title, error);
                Notify(title, "定时任务执行失败：" + error, false);
            }
        }
        catch (OperationCanceledException)
        {
            if (_lifetimeCts.IsCancellationRequested)
            {
                _logger.LogInformation("ClassIsland 正在退出，定时任务「{Name}」已取消", title);
            }
            else
            {
                _logger.LogWarning("定时任务「{Name}」执行超时（{Seconds} 秒）", title, JobTimeout.TotalSeconds);
                Notify(title, "定时任务执行超时，本次已取消。", false);
            }
        }
        catch (Exception ex)
        {
            executed = true;
            _logger.LogError(ex, "定时任务「{Name}」执行异常", title);
            Notify(title, "定时任务执行失败：" + ex.Message, false);
        }
        finally
        {
            try
            {
                if (executed)
                {
                    // 更新最近执行时间、一次性任务停用，并保存。
                    _store.MarkRun(job.Id);
                }
                else
                {
                    _logger.LogInformation("定时任务「{Name}」本次未执行完成，不更新最近执行时间", title);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "记录定时任务「{Name}」的执行时间失败", title);
            }
            finally
            {
                EndRun(job);
            }
        }
    }

    /// <summary>解析任务里的项目 id，然后直接运行该项目。</summary>
    private static async Task<(bool Success, string Error)> RunSaiProjectAsync(
        ScheduleJob job, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(job.ProjectId, out var projectId))
        {
            return (false, "SuperAutoIsland 项目 id 无效。");
        }

        return await SuperAutoIslandRunner.RunProjectAsync(
            projectId,
            string.IsNullOrWhiteSpace(job.Name) ? "AIIsland Agent 定时项目" : job.Name,
            cancellationToken);
    }

    private static string Truncate(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
        {
            return text ?? string.Empty;
        }

        return text.Substring(0, maxLength) + "…";
    }

    private void Notify(string title, string body, bool speak)
    {
        try
        {
            AgentNotificationProvider.Instance?.Show(title, body, speak);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "展示定时任务提醒失败");
        }
    }

    private bool TryBeginRun(ScheduleJob job)
    {
        lock (_runningGate)
        {
            return _running.Add(job.Id);
        }
    }

    private void EndRun(ScheduleJob job)
    {
        lock (_runningGate)
        {
            _running.Remove(job.Id);
        }
    }
}
