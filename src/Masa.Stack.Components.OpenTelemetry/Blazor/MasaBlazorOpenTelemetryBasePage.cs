using Masa.Stack.Components.OpenTelemetry.UiTrace;

namespace Masa.Stack.Components.OpenTelemetry.Blazor;

public partial class MasaBlazorOpenTelemetryBasePage : NextTickComponentBase
{
    static ActivitySource ActivitySource => new(MasaBlazorWasmConstants.MasaBlazorWasmActivitySourceName);

    [Inject] ILoggerFactory LoggerFactory { get; set; } = default!;

    [Inject] IJSRuntime JSRuntime { get; set; } = default!;

    [Inject] TokenProvider TokenProvider { get; set; } = default!;

    [Inject] public NavigationManager NavigationManager { get; set; } = default!;

    protected ILogger Logger => LoggerFactory.CreateLogger(GetType());

    internal Activity? Activity { get; set; } = default;

    protected virtual string BaseUrlPrefix => "/";

    private bool isPage = false;

    protected override void OnInitialized()
    {
        if (RouteUtils.IsPage(GetType(), NavigationManager, BaseUrlPrefix, out var routeTemplate))
        {
            isPage = true;
            Activity = NavControllerHelper.StartPageActivity(ActivitySource!, this, NavigationManager, BaseUrlPrefix, MasaBlazorActivityContent.UserAgent);
            if (Activity != null)
            {
                Activity.SetTag(MasaBlazorWasmConstants.BlazorPageRouter, routeTemplate);
                Activity.SetTag(MasaBlazorWasmConstants.HttpRequestTarget, routeTemplate);
                Activity.DisplayName = routeTemplate!;
            }
        }
        else
        {
            isPage = false;
        }
        base.OnInitialized();
    }

    protected override async Task OnInitializedAsync()
    {
        if (isPage && Activity != null)
        {
            var token = await TokenProvider.GetAccessTokenAsync();
            // SetUserIdentity 内部同时处理模拟审计归因（act → enduser.actor.*），详见其注释
            if (NavControllerHelper.SetUserIdentity(Activity, token))
            {
                var ip = await MasaBlazorActivityContent.GetIpAsync();
                if (!string.IsNullOrEmpty(ip))
                    Activity.SetTag(MasaBlazorWasmConstants.ClientIp, ip);
            }
        }
        await base.OnInitializedAsync();
    }

    protected override void OnAfterRender(bool firstRender)
    {
        if (firstRender)
        {
            Activity?.SetTag(MasaBlazorWasmConstants.BlazorPageFirstShowTime, MasaBlazorWasmConstants.UnixTimespan(DateTime.Now));
            Activity?.SetTag(MasaBlazorWasmConstants.HttpRequestStatusCode, "200");

            //通过auth菜单获取页面的名称
            var title = GetPageTitle();
            if (!string.IsNullOrEmpty(title))
                Activity?.SetTag(MasaBlazorWasmConstants.BlazorPageTitle, title);
        }
        base.OnAfterRender(firstRender);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && isPage)
        {
            await UiTraceHostSetup.EnsureScriptAsync(JSRuntime);
        }
        if (firstRender && string.IsNullOrEmpty(MasaBlazorActivityContent.UserAgent))
        {
            MasaBlazorActivityContent.UserAgent = await JSRuntime.InvokeAsync<string>("eval", "navigator.userAgent");
            if (!string.IsNullOrEmpty(MasaBlazorActivityContent.UserAgent) && Activity != null)
            {
                Activity.SetTag(MasaBlazorWasmConstants.HttpRequestUserAgent, MasaBlazorActivityContent.UserAgent);
            }
        }
        await base.OnAfterRenderAsync(firstRender);
    }

    protected virtual string? GetPageTitle()
    {
        return Activity?.GetTagItem(MasaBlazorWasmConstants.BlazorPageRouter)?.ToString();
    }

    private void EndPageActivity()
    {
        if (isPage)
        {
            BeforeEnd();
            var url = Activity?.GetTagItem(MasaBlazorWasmConstants.BlazorPagePath)?.ToString();
            if (!string.IsNullOrEmpty(Activity?.Id))
                Activity.Stop();
            if (!string.IsNullOrEmpty(url))
            {
                MasaBlazorActivityContent.RemovePage(url);
            }
        }
    }

    private void BeforeEnd()
    {
        var activity = MasaBlazorActivityContent.CurrentActivity;
        if (activity == null || string.IsNullOrEmpty(activity.Id))
            return;
        var toPath = activity.GetTagItem(MasaBlazorWasmConstants.BlazorPagePath)?.ToString();
        var currentUrl = Activity?.GetTagItem(MasaBlazorWasmConstants.BlazorPagePath)?.ToString();
        if (!string.IsNullOrEmpty(currentUrl) && currentUrl != toPath)
        {
            Activity!.SetTag(MasaBlazorWasmConstants.BlazorPageToPath, toPath);
        }
    }

    protected override ValueTask DisposeAsyncCore()
    {
        EndPageActivity();
        return base.DisposeAsyncCore();
    }

    public IDisposable? GetLogScope(ILogger? logger = null)
    {
        logger ??= Logger;
        if (logger == null)
            return null;
        var scopeList = BuildLogScopeKeyValueList();
        return scopeList.Count == 0 ? null : logger.BeginScope(scopeList);
    }

    private IReadOnlyList<KeyValuePair<string, object?>> BuildLogScopeKeyValueList()
    {
        var d = GetLogScopeValues();
        if (d.Count == 0)
            return Array.Empty<KeyValuePair<string, object?>>();
        return d.Select(kv => new KeyValuePair<string, object?>(kv.Key, kv.Value)).ToList();
    }

    public IDictionary<string, object> GetLogScopeValues()
    {
        var currentAcitivity = Activity ?? MasaBlazorActivityContent.CurrentActivity;
        if (currentAcitivity == null)
            return new Dictionary<string, object>();
        var dicSope = new Dictionary<string, object>();
        var lastUserId = currentAcitivity.GetTagItem(MasaBlazorWasmConstants.LastLoginUserId)?.ToString();
        if (!string.IsNullOrEmpty(lastUserId))
            dicSope.Add(MasaBlazorWasmConstants.LastLoginUserId, lastUserId);

        // 模拟登录时把操作者一并写进日志作用域，模拟窗口内的日志才能归因到真实的操作者
        var actorUserId = currentAcitivity.GetTagItem(MasaBlazorWasmConstants.SessionActorUserId)?.ToString();
        if (!string.IsNullOrEmpty(actorUserId))
            dicSope.Add(MasaBlazorWasmConstants.SessionActorUserId, actorUserId);

        string[] items = [
            MasaBlazorWasmConstants.BlazorPagePath,
            MasaBlazorWasmConstants.BlazorPageRouter,
            MasaBlazorWasmConstants.BlazorPageModuleCode,
            MasaBlazorWasmConstants.BlazorPageModuleName,
            MasaBlazorWasmConstants.BlazorPageModuleVersion,
            MasaBlazorWasmConstants.ClientIp
            ];
        foreach (var key in items)
        {
            var value = currentAcitivity.GetTagItem(key)?.ToString();
            if (string.IsNullOrEmpty(value)) continue;
            dicSope.Add(key, value);
        }
        dicSope.Add("traceid", currentAcitivity.TraceId.ToString());
        dicSope.Add("spanid", currentAcitivity.SpanId.ToString());
        return dicSope;
    }
}