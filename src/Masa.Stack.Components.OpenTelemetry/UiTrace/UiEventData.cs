using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Masa.Stack.Components.OpenTelemetry.UiTrace;

/// <summary>
/// 事件参数采集：失败时写入 ex.Data["RawData"]。
/// 自动取处理委托闭包里捕获的变量（如 <c>()=>ValueChanged(item)</c> 中的 item）以及非 EventArgs 的回调参数，
/// 仅在失败时调用，成功路径无反射开销。
/// </summary>
public static class UiEventData
{
    /// <summary>
    /// 异常数据键
    /// </summary>
    public const string RawDataKey = "RawData";

    private const int MaxValueLength = 500;
    private const int MaxStringLength = 100;

    // 日志采集不能因为正则回溯拖慢或卡住业务，统一限时
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly Regex SensitiveName = new("password|pwd|token|secret|passwd|密码", RegexOptions.IgnoreCase | RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex SensitiveJson = new("\"([^\"]*(?:password|pwd|token|secret|passwd)[^\"]*)\"\\s*:\\s*\"[^\"]*\"", RegexOptions.IgnoreCase | RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex HoistedName = new(@"^<(.+)>\d+__\d+$", RegexOptions.Compiled, RegexTimeout);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = 6
    };

    /// <summary>
    /// 采集事件参数：闭包捕获变量 + 非 EventArgs 的回调参数；方法组（目标为组件自身）没有参数
    /// </summary>
    public static Dictionary<string, object?> Capture(EventCallbackWorkItem callback, object? arg)
    {
        var data = new Dictionary<string, object?>();
        try
        {
            if (UiEventTracer.GetDelegate(callback) is { } multicast)
            {
                foreach (var d in multicast.GetInvocationList())
                    CollectClosure(d.Target, data, 0);
            }

            // MouseEventArgs/KeyboardEventArgs 等 DOM 事件参数没有业务价值，ChangeEventArgs 可能含用户输入，均不记录
            if (arg != null && arg is not EventArgs && !IsSkippable(arg))
                data["Arg"] = arg;
        }
        catch
        {
            // 采集失败不影响业务
        }

        return data;
    }

    /// <summary>
    /// 转成单行文本：<c>item={...}, Arg=...</c>；无参数返回 null
    /// </summary>
    public static string? Format(IReadOnlyDictionary<string, object?> data)
        => data.Count == 0 ? null : string.Join(", ", data.Select(kv => $"{kv.Key}={FormatValue(kv.Key, kv.Value)}"));

    private static void CollectClosure(object? target, Dictionary<string, object?> data, int depth)
    {
        if (target == null || depth > 2 || !IsCompilerGenerated(target.GetType()))
            return;

        // lambda 闭包类（<>c__DisplayClass）的捕获变量字段由编译器生成为 public，无需绕过可访问性
        foreach (var field in target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            if (field.Name.StartsWith("<>4__this", StringComparison.Ordinal))
                continue;

            var value = field.GetValue(target);
            if (value != null && IsCompilerGenerated(field.FieldType))
            {
                CollectClosure(value, data, depth + 1);
                continue;
            }

            if (value != null && IsSkippable(value))
                continue;

            data[CleanName(field.Name)] = value;
        }
    }

    // 只展开 lambda 闭包类（<>c__DisplayClass）；匿名类型/record 等同样带 CompilerGenerated，但属于业务数据，不能展开
    private static bool IsCompilerGenerated(Type type)
        => type.Name.Contains("DisplayClass", StringComparison.Ordinal) && type.IsDefined(typeof(CompilerGeneratedAttribute), false);

    private static bool IsSkippable(object value)
        => value is ComponentBase or Delegate or Task or Stream or Type or CancellationToken or IServiceProvider;

    private static string CleanName(string fieldName)
    {
        try
        {
            var m = HoistedName.Match(fieldName);
            return m.Success ? m.Groups[1].Value : fieldName;
        }
        catch (RegexMatchTimeoutException)
        {
            return fieldName;
        }
    }

    // 匹配超时按敏感处理，宁可多脱敏也不泄露
    private static bool IsSensitiveName(string name)
    {
        try
        {
            return SensitiveName.IsMatch(name);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    private static string FormatValue(string name, object? value)
    {
        if (value == null)
            return "null";
        if (IsSensitiveName(name))
            return "***";

        string text;
        switch (value)
        {
            case string s:
                text = s.Length > MaxStringLength ? $"\"{s[..MaxStringLength]}…\"" : $"\"{s}\"";
                break;
            case bool or char or Enum or Guid or DateTime or DateTimeOffset or TimeSpan or decimal:
                text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                break;
            case IConvertible when value.GetType().IsPrimitive:
                text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                break;
            default:
                try
                {
                    text = SensitiveJson.Replace(JsonSerializer.Serialize(value, JsonOptions), "\"$1\":\"***\"");
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // 序列化失败或脱敏正则超时：不输出原值，只记录类型名
                    text = value.GetType().FullName ?? value.GetType().Name;
                }

                break;
        }

        return text.Length > MaxValueLength ? text[..MaxValueLength] + "…" : text;
    }
}
