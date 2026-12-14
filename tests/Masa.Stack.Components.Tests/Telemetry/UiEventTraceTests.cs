using Masa.Stack.Components.OpenTelemetry.UiTrace;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Masa.Stack.Components.Tests.Telemetry;

/// <summary>
/// 锁住事件追踪对运行时内部结构的依赖：EventCallbackWorkItem 的 _delegate 与 lambda 闭包捕获变量。
/// 运行时改名时这些用例会先失败，而不是在线上静默丢失事件参数。
/// </summary>
public class UiEventTraceTests
{
    private static Task Handle(string item) => Task.CompletedTask;

    [Fact]
    public void GetDelegate_ReturnsHandlerOfCallback()
    {
        Func<Task> handler = () => Handle("a");
        var work = new EventCallbackWorkItem(handler);

        var result = UiEventTracer.GetDelegate(work);

        Assert.Same(handler, result);
    }

    [Fact]
    public void ResolveHandler_ContainsMethodName()
    {
        var work = new EventCallbackWorkItem((Func<Task>)(() => Handle("a")));

        var handler = UiEventTracer.ResolveHandler(work);

        Assert.NotEqual("(unknown)", handler);
    }

    [Fact]
    public void Capture_ReadsClosureVariables()
    {
        var item = "order-1";
        var work = new EventCallbackWorkItem((Func<Task>)(() => Handle(item)));

        var data = UiEventData.Capture(work, null);

        Assert.Equal("order-1", data["item"]);
        Assert.Contains("item=\"order-1\"", UiEventData.Format(data));
    }

    [Fact]
    public void Capture_MasksSensitiveVariables()
    {
        var password = "p@ss";
        var work = new EventCallbackWorkItem((Func<Task>)(() => Handle(password)));

        var text = UiEventData.Format(UiEventData.Capture(work, null));

        Assert.Equal("password=***", text);
    }
}
