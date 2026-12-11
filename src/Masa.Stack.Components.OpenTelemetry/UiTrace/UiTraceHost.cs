namespace Masa.Stack.Components.OpenTelemetry.UiTrace;

/// <summary>
/// 事件追踪与宿主应用之间的挂接点。追踪核心（<see cref="UiEventTracer"/>）不依赖具体业务工程，
/// 页面上下文、业务异常判定等由宿主在启动时（如 ModuleInitializer）一次性设置，未设置时按默认行为运行。
/// </summary>
public static class UiTraceHost
{
    /// <summary>
    /// 当前页面的 Activity。事件处理开始时会把它设为 <see cref="Activity.Current"/>，使处理中的 HTTP 等调用挂到页面 Trace 下
    /// </summary>
    public static Func<Activity?>? CurrentActivity { get; set; }

    /// <summary>
    /// 当前页面类型名，写入日志的 Page 字段
    /// </summary>
    public static Func<string?>? PageName { get; set; }

    /// <summary>
    /// 为日志创建带页面上下文（用户、路由、模块等）的 Scope；返回值在记录日志后释放
    /// </summary>
    public static Func<ILogger, IDisposable?>? BeginLogScope { get; set; }

    /// <summary>
    /// 是否为业务可预期的异常：只记触发上下文，不记堆栈。
    /// 未设置时按类型名识别 UserFriendlyException（含派生类），不依赖具体程序集
    /// </summary>
    public static Func<Exception, bool>? IsBusinessException { get; set; }

    internal static Activity? GetCurrentActivity() => Invoke(CurrentActivity);

    internal static string? GetPageName() => Invoke(PageName);

    internal static IDisposable? CreateLogScope(ILogger logger)
    {
        try
        {
            return BeginLogScope?.Invoke(logger);
        }
        catch
        {
            return null;
        }
    }

    internal static bool IsBusiness(Exception ex)
    {
        try
        {
            return IsBusinessException != null ? IsBusinessException(ex) : IsUserFriendlyException(ex);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsUserFriendlyException(Exception ex)
    {
        for (var type = ex.GetType(); type != null; type = type.BaseType)
        {
            if (type.Name == "UserFriendlyException")
                return true;
        }
        return false;
    }

    private static T? Invoke<T>(Func<T?>? provider)
    {
        try
        {
            return provider == null ? default : provider();
        }
        catch
        {
            return default;
        }
    }
}
