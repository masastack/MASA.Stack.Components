using Microsoft.JSInterop;

namespace Masa.Stack.Components.OpenTelemetry.UiTrace;

/// <summary>
/// 一次用户交互的 DOM 轨迹（由 wwwroot/js/ui-trace.js 在捕获阶段采集），用于回答“用户点的是哪个元素”
/// </summary>
public sealed class UiBreadcrumb
{
    public DateTime Time { get; set; }

    /// <summary>
    /// DOM 事件类型：click / change / submit
    /// </summary>
    public string Type { get; set; } = string.Empty;

    public string Tag { get; set; } = string.Empty;

    public string? Id { get; set; }

    public string? Class { get; set; }

    /// <summary>
    /// 按钮/元素文字（已截断；输入框不含值）
    /// </summary>
    public string? Text { get; set; }

    public string? Href { get; set; }

    public string? Src { get; set; }

    /// <summary>
    /// 标签上显式标注的业务名称（data-track）
    /// </summary>
    public string? Track { get; set; }

    /// <summary>
    /// 元素在 DOM 中的路径（最多 5 层）
    /// </summary>
    public string? Path { get; set; }

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append(Type).Append(' ').Append(Tag);
        if (!string.IsNullOrEmpty(Id))
            sb.Append('#').Append(Id);
        if (!string.IsNullOrEmpty(Class))
            sb.Append('.').Append(Class.Replace(' ', '.'));
        Append(sb, "track", Track);
        Append(sb, "text", Text);
        Append(sb, "href", Href);
        Append(sb, "src", Src);
        Append(sb, "path", Path);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
            sb.Append(' ').Append(name).Append("=\"").Append(value).Append('"');
    }
}

/// <summary>
/// 最近用户交互轨迹的环形缓冲，由 JS 推入，UiEventTracer 在记录事件/异常日志时读取
/// </summary>
public static class UiBreadcrumbStore
{
    private const int Capacity = 30;
#if NET9_0_OR_GREATER
    private static readonly System.Threading.Lock Gate = new();
#else
    private static readonly object Gate = new();
#endif
    private static readonly Queue<UiBreadcrumb> Items = new();

    /// <summary>
    /// 最近一条轨迹，没有则为 null
    /// </summary>
    public static UiBreadcrumb? Latest
    {
        get
        {
            lock (Gate)
            {
                return Items.Count == 0 ? null : Items.Last();
            }
        }
    }

    [JSInvokable("PushUiBreadcrumb")]
    public static void Push(UiBreadcrumb item)
    {
        if (item == null)
            return;
        item.Time = DateTime.Now;
        lock (Gate)
        {
            Items.Enqueue(item);
            while (Items.Count > Capacity)
                Items.Dequeue();
        }
    }

    /// <summary>
    /// 最近 count 条轨迹（由旧到新）
    /// </summary>
    public static IReadOnlyList<UiBreadcrumb> Recent(int count)
    {
        lock (Gate)
        {
            return Items.Skip(Math.Max(0, Items.Count - count)).ToList();
        }
    }
}
