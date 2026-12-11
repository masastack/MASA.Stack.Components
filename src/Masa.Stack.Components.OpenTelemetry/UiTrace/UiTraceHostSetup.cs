using System.Runtime.CompilerServices;

namespace Masa.Stack.Components.OpenTelemetry.UiTrace;

/// <summary>
/// 把事件追踪（<see cref="UiEventTracer"/>）挂接到本库的页面上下文：当前页面 Activity、日志 Scope。
/// 程序集加载时自动执行一次，使用方无需任何注册；业务异常判定使用 <see cref="UiTraceHost"/> 的默认规则。
/// </summary>
internal static class UiTraceHostSetup
{
    private const string ModulePath = "./_content/Masa.Stack.Components.OpenTelemetry/js/ui-trace.js";

    [ModuleInitializer]
    internal static void Initialize()
    {
        UiTraceHost.CurrentActivity = () => MasaBlazorActivityContent.CurrentActivity;
        UiTraceHost.PageName = () => MasaBlazorActivityContent.BlazorPage?.GetType().FullName;
        UiTraceHost.BeginLogScope = logger => logger.BeginScope(MasaBlazorActivityContent.GetLogScopeValues(page: MasaBlazorActivityContent.BlazorPage));
    }

    /// <summary>
    /// 在浏览器里加载 ui-trace.js（捕获阶段记录点击的 DOM 元素）。脚本自身只会生效一次，页面首次渲染时调用即可，宿主无需手动引用脚本
    /// </summary>
    internal static async Task EnsureScriptAsync(IJSRuntime jsRuntime)
    {
        try
        {
            await using var module = await jsRuntime.InvokeAsync<IJSObjectReference>("import", ModulePath);
        }
        catch
        {
            // 加载失败（如预渲染阶段无浏览器）只影响触发源定位，不影响业务
        }
    }
}
