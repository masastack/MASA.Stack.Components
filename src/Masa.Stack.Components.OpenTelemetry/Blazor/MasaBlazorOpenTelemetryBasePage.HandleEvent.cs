using Masa.Stack.Components.OpenTelemetry.UiTrace;

namespace Masa.Stack.Components.OpenTelemetry.Blazor;

/// <summary>
/// 统一事件追踪：所有继承本页面基类的页面/组件，其事件（点击、加载、刷新等）都经过这里，
/// 记录“哪个页面 → 触发源（DOM 轨迹）→ 执行的处理方法 → 异常堆栈”，页面无需再写任何包装。
/// 渲染行为与 ComponentBase 默认实现一致：事件处理前后都触发 StateHasChanged。
/// </summary>
public partial class MasaBlazorOpenTelemetryBasePage : IHandleEvent
{
    Task IHandleEvent.HandleEventAsync(EventCallbackWorkItem callback, object? arg)
    {
        var trace = UiEventTracer.Begin(Logger, this, callback, arg, NavigationManager);
        trace.MarkInvoke();
        Task task;
        try
        {
            task = callback.InvokeAsync(arg);
        }
        catch (Exception ex)
        {
            // 同步抛出的异常：记录后继续上抛，已标记 IsRecored，上层不再重复记日志
            trace.Fail(ex);
            throw;
        }

        var shouldAwaitTask = task.Status != TaskStatus.RanToCompletion && task.Status != TaskStatus.Canceled;
        if (task.Status == TaskStatus.RanToCompletion)
        {
            trace.Complete();
        }

        StateHasChanged();
        return shouldAwaitTask ? CallStateHasChangedOnAsyncCompletion(task, trace) : Task.CompletedTask;
    }

    private async Task CallStateHasChangedOnAsyncCompletion(Task task, UiEventScope trace)
    {
        try
        {
            await task;
            trace.Complete();
        }
        catch (Exception ex)
        {
            // 任务取消不是错误，也不需要再刷新界面
            if (task.IsCanceled)
            {
                return;
            }

            trace.Fail(ex);
            throw;
        }

        StateHasChanged();
    }
}
