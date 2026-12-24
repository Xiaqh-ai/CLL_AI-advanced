using Avalonia.Threading;

namespace AIIsland.Agent.Infrastructure;

/// <summary>把调用切到 Avalonia UI 线程（ClassIsland 的服务大多要求在 UI 线程使用）。</summary>
internal static class UiThread
{
    public static void Run(Action action)
    {
        if (action is null)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            Dispatcher.UIThread.Invoke(action);
        }
        catch
        {
            // ClassIsland 尚未启动完成时忽略。
        }
    }

    /// <summary>切到 UI 线程执行并等待结果；异常会正常抛回调用方。</summary>
    public static T Invoke<T>(Func<T> func)
    {
        if (func is null)
        {
            return default;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            return func();
        }

        return Dispatcher.UIThread.InvokeAsync(func).GetAwaiter().GetResult();
    }

    /// <summary>切到 UI 线程执行异步操作；异常会正常抛回调用方。</summary>
    public static async Task<T> InvokeAsync<T>(Func<Task<T>> func)
    {
        if (func is null)
        {
            return default;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            return await func();
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                completion.TrySetResult(await func());
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });

        return await completion.Task;
    }
}
