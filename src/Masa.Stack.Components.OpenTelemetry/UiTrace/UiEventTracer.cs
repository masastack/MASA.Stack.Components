using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components.Web;

namespace Masa.Stack.Components.OpenTelemetry.UiTrace;

/// <summary>
/// 交互事件统一追踪入口：由页面/组件基类的 IHandleEvent.HandleEventAsync 调用，页面无需再包装任何组件。
/// 记录“哪个页面 → 触发源（DOM 轨迹）→ 执行的处理方法 → 异常堆栈”。
/// 与宿主相关的部分（当前页面、日志 Scope、业务异常判定）通过 <see cref="UiTraceHost"/> 挂接。
/// </summary>
public static class UiEventTracer
{
    /// <summary>
    /// 异常已记录标记，与 MainLayout.OnError 的去重判断保持一致（历史拼写）
    /// </summary>
    public const string RecordedKey = "IsRecored";

    private static readonly ConcurrentDictionary<MethodBase, string> MethodNames = new();
    private static readonly AsyncLocal<UiEventScope?> Current = new();

    // EventCallbackWorkItem 的处理委托没有公开访问器；用 UnsafeAccessor 读取，替代反射绕过可访问性（运行时改名时抛 MissingMemberException，由 GetDelegate 处理）
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_delegate")]
    private static extern ref MulticastDelegate? DelegateOf(ref EventCallbackWorkItem item);

    /// <summary>
    /// 取出事件回调实际要调用的委托（可能是多播）；运行时内部字段改名等导致无法读取时返回 null
    /// </summary>
    internal static MulticastDelegate? GetDelegate(EventCallbackWorkItem callback)
    {
        try
        {
            return DelegateOf(ref callback);
        }
        catch (MissingMemberException)
        {
            return null;
        }
    }

    public static UiEventScope Begin(ILogger? logger, object component, EventCallbackWorkItem callback, object? arg, NavigationManager? navigationManager)
    {
        // 让事件处理中的 HTTP 等调用挂到当前页面的 Activity 下
        if (UiTraceHost.GetCurrentActivity() is { } current)
            Activity.Current = current;
        // 嵌套事件：处理方法内部又触发了 EventCallback（如 @bind-Value 的 ValueChanged.InvokeAsync），
        // 它经父组件的 HandleEventAsync 再次进入这里。内层不是用户操作，成功时不再重复记 Information。
        // AsyncLocal 在 async 方法内写入，方法让出后调用方的上下文不受影响，不会泄漏到其他事件。
        var nested = Current.Value is { IsFinished: false };
        var scope = new UiEventScope(logger, component, callback, arg, GetRoute(navigationManager), nested);
        Current.Value = scope;
        return scope;
    }

    internal static string DescribeEventType(object? arg) => arg switch
    {
        null => "callback",
        MouseEventArgs m => string.IsNullOrEmpty(m.Type) ? "mouse" : m.Type,
        KeyboardEventArgs k => string.IsNullOrEmpty(k.Type) ? "keyboard" : k.Type,
        TouchEventArgs t => string.IsNullOrEmpty(t.Type) ? "touch" : t.Type,
        ChangeEventArgs => "change/input",
        EventArgs e => e.GetType().Name.Replace("EventArgs", string.Empty),
        _ => arg.GetType().Name
    };

    /// <summary>
    /// 与原 MObservable 的 EventName 保持同一命名（OnClick/OnChange...），便于与历史日志统一检索
    /// </summary>
    internal static string DescribeEventName(object? arg) => arg switch
    {
        null => "Callback",
        MouseEventArgs { Type: "click" } => "OnClick",
        MouseEventArgs { Type: "dblclick" } => "OnDoubleClick",
        MouseEventArgs { Type: "contextmenu" } => "OnContextMenu",
        ChangeEventArgs => "OnChange",
        _ => "On" + DescribeEventType(arg).Replace("/", string.Empty)
    };

    /// <summary>
    /// 参数是否为浏览器 DOM 事件（Microsoft.AspNetCore.Components.Web 下的 EventArgs 或 ChangeEventArgs）
    /// </summary>
    internal static bool IsDomEvent(object? arg)
        => arg is ChangeEventArgs
           || arg?.GetType().Namespace?.StartsWith("Microsoft.AspNetCore.Components.Web", StringComparison.Ordinal) == true;

    internal static string ResolveHandler(EventCallbackWorkItem callback)
    {
        try
        {
            if (GetDelegate(callback) is { } multicast)
                return string.Join(" | ", multicast.GetInvocationList().Select(d => FormatMethod(d.Method)));
        }
        catch
        {
            // 反射失败不影响业务
        }

        return "(unknown)";
    }

    /// <summary>
    /// 无 DOM 轨迹时的 Label 兜底：处理方法短名；匿名 lambda（编译器生成名）则用“组件类型名.事件名”，保证不为空
    /// </summary>
    internal static string ResolveHandlerLabel(EventCallbackWorkItem callback, object component, object? arg)
    {
        try
        {
            if (GetDelegate(callback) is { } multicast)
            {
                var method = multicast.GetInvocationList().Select(d => d.Method).FirstOrDefault(m => !m.Name.Contains('<'));
                if (method != null)
                    return method.Name;
            }
        }
        catch
        {
            // 反射失败不影响业务
        }

        return $"{component.GetType().Name}.{DescribeEventName(arg)}";
    }

    private static string FormatMethod(MethodInfo method)
        => MethodNames.GetOrAdd(method, static m => $"{m.DeclaringType?.FullName ?? "?"}.{m.Name}");

    private static string? GetRoute(NavigationManager? navigationManager)
    {
        try
        {
            return navigationManager == null ? null : new Uri(navigationManager.Uri).AbsolutePath;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// 单次事件的追踪上下文，在事件分发入口创建，处理完成/失败时记录日志
/// </summary>
public sealed class UiEventScope
{
    // 触发源轨迹有效期：捕获 JS 轨迹到事件分发之间含 300ms 的点击防抖，放宽到 1.5s
    private static readonly TimeSpan BreadcrumbWindow = TimeSpan.FromMilliseconds(1500);
    private const string RejectedKey = "UiEventRejectedLogged";

    private readonly ILogger? _logger;
    private readonly object _component;
    private readonly EventCallbackWorkItem _callback;
    private readonly object? _arg;
    private readonly string? _route;
    private readonly DateTime _beginTime = DateTime.Now;
    private readonly UiBreadcrumb? _breadcrumb = UiBreadcrumbStore.Latest;
    private long _invokeTimestamp = Stopwatch.GetTimestamp();
    private bool _finished;
    private readonly bool _nested;

    /// <summary>
    /// 是否已记录完成/失败；嵌套判定用，已结束的外层事件不算嵌套
    /// </summary>
    internal bool IsFinished => _finished;

    internal UiEventScope(ILogger? logger, object component, EventCallbackWorkItem callback, object? arg, string? route, bool nested)
    {
        _nested = nested;
        _logger = logger;
        _component = component;
        _callback = callback;
        _arg = arg;
        _route = route;
    }

    /// <summary>
    /// 在真正调用处理方法前标记，使耗时不包含点击防抖等待
    /// </summary>
    public void MarkInvoke() => _invokeTimestamp = Stopwatch.GetTimestamp();

    /// <summary>
    /// 事件正常结束：点击类事件（click/dblclick/contextmenu）一律记 Information 以便还原用户操作轨迹；
    /// 数据加载、刷新、定时器等非点击事件正常结束不记录，只有异常才由 Fail 记录。
    /// </summary>
    public void Complete()
    {
        if (_finished)
            return;
        _finished = true;
        if (_logger == null || !IsClick || !_logger.IsEnabled(LogLevel.Information))
            return;

        using var scope = UiTraceHost.CreateLogScope(_logger);
        _logger.LogInformation(
            "Event completed: {Time} {Label} {EventName} {Source} -> {Handler} | Page={Page} Route={Route} Component={Component} Elapsed={ElapsedMs}ms",
            _beginTime, Label, UiEventTracer.DescribeEventName(_arg), DescribeSource(), UiEventTracer.ResolveHandler(_callback),
            UiTraceHost.GetPageName(), _route, _component.GetType().FullName, ElapsedMs);
    }

    private bool IsClick => _arg is MouseEventArgs { Type: "click" or "dblclick" or "contextmenu" };

    public void Fail(Exception ex)
    {
        if (_finished)
            return;
        _finished = true;
        if (_logger == null || ex is OperationCanceledException)
            return;

        using var scope = UiTraceHost.CreateLogScope(_logger);
        var eventName = UiEventTracer.DescribeEventName(_arg);
        var handler = UiEventTracer.ResolveHandler(_callback);
        var pageName = UiTraceHost.GetPageName();
        // 事件参数：失败时才采集；同时写入 ex.Data["RawData"]
        var rawData = UiEventData.Capture(_callback, _arg);
        var data = UiEventData.Format(rawData);

        if (UiTraceHost.IsBusiness(ex))
        {
            // 业务校验类提示属预期行为，只记触发上下文，不记堆栈；嵌套事件内层已记过则外层不再重复
            if (ex.Data.Contains(RejectedKey))
                return;
            try
            {
                ex.Data[RejectedKey] = true;
            }
            catch
            {
                // Data 不可写时忽略
            }

            _logger.LogWarning(
                "Event rejected: {Time} {Label} {EventName} {Source} -> {Handler} | Page={Page} Route={Route} Message={Message} Data={Data}",
                _beginTime, Label, eventName, DescribeSource(), handler, pageName, _route, ex.Message, data);
            return;
        }

        AttachRawData(ex, rawData);

        var alreadyRecorded = ex.Data.Contains(UiEventTracer.RecordedKey);
        MarkRecorded(ex);
        if (alreadyRecorded)
        {
            // 内层事件已记录过堆栈，这里只补充外层触发上下文
            _logger.LogWarning(
                "Event error (propagated, stack already recorded): {Time} {Label} {EventName} {Source} -> {Handler} | Page={Page} Route={Route} ExceptionType={ExceptionType} Data={Data}",
                _beginTime, Label, eventName, DescribeSource(), handler, pageName, _route, ex.GetType().FullName, data);
            return;
        }

        _logger.LogError(ex,
            "Event error: {Time} {Label} {EventName} {Source} -> {Handler} | Page={Page} Route={Route} Component={Component} Elapsed={ElapsedMs}ms ExceptionType={ExceptionType} Data={Data} RecentActions={RecentActions}",
            _beginTime, Label, eventName, DescribeSource(), handler, pageName, _route, _component.GetType().FullName, ElapsedMs,
            ex.GetType().FullName, data, string.Join(" ; ", UiBreadcrumbStore.Recent(5).Select(b => $"{b.Time:HH:mm:ss.fff} {b}")));
    }

    private static void AttachRawData(Exception ex, Dictionary<string, object?> rawData)
    {
        // 内层已记录过则保留内层数据，不被外层覆盖
        if (rawData.Count == 0 || ex.Data.Contains(UiEventData.RawDataKey))
            return;
        try
        {
            ex.Data[UiEventData.RawDataKey] = rawData;
        }
        catch
        {
            // Data 不可写时忽略
        }
    }

    private double ElapsedMs => Stopwatch.GetElapsedTime(_invokeTimestamp).TotalMilliseconds;

    /// <summary>
    /// 触发源轨迹只对“DOM 事件”或“嵌套在 DOM 事件内的回调”有效。
    /// 上拉加载、定时器等非 DOM 触发的回调即使 1.5s 内刚好有过点击，也不能把那次点击当作触发源。
    /// </summary>
    private UiBreadcrumb? MatchedBreadcrumb
        => _breadcrumb != null
           && (_nested || UiEventTracer.IsDomEvent(_arg))
           && _beginTime - _breadcrumb.Time <= BreadcrumbWindow
            ? _breadcrumb
            : null;

    /// <summary>
    /// 等同原 MObservable 的 Label，永不为空。优先级：
    /// 含中文的 data-track → 含中文的元素文字 → data-track → 元素文字 → 处理方法名（无 DOM 轨迹的加载/刷新等回调，其 data-track 即方法名）
    /// </summary>
    private string Label
    {
        get
        {
            var b = MatchedBreadcrumb;
            var track = b?.Track;
            var text = b?.Text;
            if (HasChinese(track))
                return track;
            if (HasChinese(text))
                return text;
            if (!string.IsNullOrWhiteSpace(track))
                return track;
            if (!string.IsNullOrWhiteSpace(text))
                return text;
            return UiEventTracer.ResolveHandlerLabel(_callback, _component, _arg);
        }
    }

    private static bool HasChinese([NotNullWhen(true)] string? value)
        => !string.IsNullOrEmpty(value) && value.Any(c => c >= '\u4e00' && c <= '\u9fff');

    private string DescribeSource() => MatchedBreadcrumb?.ToString() ?? "(no dom trace)";

    private static void MarkRecorded(Exception ex)
    {
        try
        {
            ex.Data[UiEventTracer.RecordedKey] = true;
        }
        catch
        {
            // Data 不可写时忽略
        }
    }
}
