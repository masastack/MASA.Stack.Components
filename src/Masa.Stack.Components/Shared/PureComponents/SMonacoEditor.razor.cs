namespace Masa.Stack.Components;

/// <summary>
/// Monaco editor that follows the active skin: the editor palette (background, text, selection, syntax colours) is built
/// from the skin's CSS variables and is re-applied whenever the skin or the light / dark mode changes.
/// </summary>
public partial class SMonacoEditor : IDisposable
{
    private const string ModulePath = "./_content/Masa.Stack.Components/js/monaco-theme.js";

    // Injected by the framework, so the compiler's non-null warning does not apply.
#pragma warning disable CS8618
    [Inject]
    private SkinManager SkinManager { get; set; }

    [Inject]
    private IJSRuntime Js { get; set; }
#pragma warning restore CS8618

    [Parameter]
    public string Value { get; set; } = string.Empty;

    [Parameter]
    public EventCallback<string> ValueChanged { get; set; }

    [Parameter]
    public bool ReadOnly { get; set; }

    [Parameter]
    public string Language { get; set; } = "json";

    [Parameter]
    public string Height { get; set; } = "312px";

    /// <summary>Extra class of the rounded container.</summary>
    [Parameter]
    public string? Class { get; set; }

    /// <summary>Extra style of the rounded container.</summary>
    [Parameter]
    public string? Style { get; set; }

    /// <summary>Content rendered above the editor, inside the container.</summary>
    [Parameter]
    public RenderFragment? HeaderContent { get; set; }

    private ElementReference _host;
    private MMonacoEditor? _editor;
    private IJSObjectReference? _module;
    private bool _readOnlyApplied;
    private bool _disposed;
    private int _themeVersion;
    private string _background = "var(--ms-surface-subtle)";

    private async Task<object> InitOptions()
    {
        // monaco.editor.create applies its `theme` option to the whole page, so the skin theme has to be defined
        // before the editor is created, otherwise the editor would reset it to the built-in one.
        var theme = await DefineSkinThemeAsync() ?? (SkinManager.IsDark ? "vs-dark" : "vs");

        return new
        {
            theme,
            automaticLayout = true,
            language = Language,
            readOnly = ReadOnly
        };
    }

    protected override void OnInitialized()
    {
        _readOnlyApplied = ReadOnly;
        SkinManager.Changed += OnSkinChanged;
    }

    protected override async Task OnParametersSetAsync()
    {
        if (_editor is not null && _readOnlyApplied != ReadOnly)
        {
            _readOnlyApplied = ReadOnly;
            await _editor.UpdateOptionsAsync(new { readOnly = ReadOnly });
        }
    }

    private void OnSkinChanged() => _ = InvokeAsync(ApplyThemeAsync);

    private async Task ApplyThemeAsync()
    {
        var name = await DefineSkinThemeAsync();
        if (name is not null && !_disposed && _editor is not null)
        {
            await SafeAsync(() => _editor.SetThemeAsync(name));
        }
    }

    /// <summary>Reads the active skin from the DOM and defines it as a Monaco theme; returns the theme name.</summary>
    private async Task<string?> DefineSkinThemeAsync()
    {
        if (_disposed || _editor is null) return null;

        string? name = null;
        await SafeAsync(async () =>
        {
            _module ??= await Js.InvokeAsync<IJSObjectReference>("import", ModulePath);
            var colors = await _module.InvokeAsync<Dictionary<string, string>>("readPalette", _host, SkinManager.IsDark);
            if (_disposed) return;

            if (colors.TryGetValue("surfaceSubtle", out var subtle) && _background != subtle)
            {
                _background = subtle;
                StateHasChanged();
            }

            // Monaco keeps every defined theme for the whole page, a fresh name guarantees the new colours are picked up.
            var themeName = $"masa-stack-{++_themeVersion}";
            await _editor.DefineThemeAsync(themeName, BuildTheme(colors, SkinManager.IsDark));
            name = themeName;
        });

        return name;
    }

    private static async Task SafeAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is JSDisconnectedException or ObjectDisposedException or TaskCanceledException)
        {
            // The circuit / component went away while the theme was being applied.
        }
    }
    private static StandaloneThemeData BuildTheme(IReadOnlyDictionary<string, string> c, bool dark)
    {
        string Get(string key, string fallback) => c.TryGetValue(key, out var value) ? value : fallback;
        // Monaco takes colours as #RRGGBB or #RRGGBBAA, the alpha is appended as hex.
        static string Alpha(string color, int alpha) => color + alpha.ToString("X2");
        static string Raw(string color) => color.TrimStart('#');

        var background = Get("surfaceSubtle", dark ? "#1E1E1E" : "#F6F8FD");
        var container = Get("surfaceContainer", dark ? "#252526" : "#FFFFFF");
        var border = Get("border", dark ? "#3C3C3C" : "#E4E8F3");
        var emphasis2 = Get("emphasis2", dark ? "#D4D4D4" : "#323D6F");
        var regular = Get("regular", dark ? "#CCCCCC" : "#485585");
        var regular3 = Get("regular3", dark ? "#6E7681" : "#A3AED0");
        var primary = Get("primary", "#4318FF");
        var info = Get("info", "#37A7FF");
        var success = Get("success", "#00B42A");
        var error = Get("error", "#BA1A1A");
        var highlight = Get("highlight", "#FF7D00");

        return new StandaloneThemeData
        {
            Base = dark ? "vs-dark" : "vs",
            inherit = true,
            rules = new[]
            {
                new TokenThemeRule { token = string.Empty, foreground = Raw(emphasis2) },
                new TokenThemeRule { token = "comment", foreground = Raw(regular3), fontStyle = "italic" },
                new TokenThemeRule { token = "delimiter", foreground = Raw(regular) },
                new TokenThemeRule { token = "string", foreground = Raw(success) },
                new TokenThemeRule { token = "string.key.json", foreground = Raw(primary) },
                new TokenThemeRule { token = "string.value.json", foreground = Raw(success) },
                new TokenThemeRule { token = "number", foreground = Raw(highlight) },
                new TokenThemeRule { token = "keyword", foreground = Raw(info) },
                new TokenThemeRule { token = "attribute.name", foreground = Raw(primary) },
                new TokenThemeRule { token = "attribute.value", foreground = Raw(success) },
                new TokenThemeRule { token = "tag", foreground = Raw(primary) },
                new TokenThemeRule { token = "type", foreground = Raw(info) },
                new TokenThemeRule { token = "invalid", foreground = Raw(error) },
            },
            colors = new Dictionary<string, string>
            {
                { "editor.background", background },
                { "editor.foreground", emphasis2 },
                { "editorGutter.background", background },
                { "editorLineNumber.foreground", regular3 },
                { "editorLineNumber.activeForeground", regular },
                { "editorCursor.foreground", primary },
                { "editor.selectionBackground", Alpha(primary, 0x33) },
                { "editor.inactiveSelectionBackground", Alpha(primary, 0x1F) },
                { "editor.selectionHighlightBackground", Alpha(primary, 0x1F) },
                { "editor.wordHighlightBackground", Alpha(primary, 0x1F) },
                { "editor.findMatchBackground", Alpha(highlight, 0x55) },
                { "editor.findMatchHighlightBackground", Alpha(highlight, 0x33) },
                { "editor.lineHighlightBackground", Alpha(container, 0x80) },
                { "editor.lineHighlightBorder", "#00000000" },
                { "editorIndentGuide.background", border },
                { "editorIndentGuide.activeBackground", regular3 },
                { "editorWhitespace.foreground", border },
                { "editorBracketMatch.background", Alpha(primary, 0x22) },
                { "editorBracketMatch.border", primary },
                { "editorError.foreground", error },
                { "editorWidget.background", container },
                { "editorWidget.border", border },
                { "editorSuggestWidget.background", container },
                { "editorSuggestWidget.border", border },
                { "editorSuggestWidget.foreground", emphasis2 },
                { "editorSuggestWidget.selectedBackground", Alpha(primary, 0x22) },
                { "editorHoverWidget.background", container },
                { "editorHoverWidget.border", border },
                { "input.background", container },
                { "input.foreground", emphasis2 },
                { "input.border", border },
                { "focusBorder", primary },
                { "scrollbarSlider.background", Alpha(regular3, 0x44) },
                { "scrollbarSlider.hoverBackground", Alpha(regular3, 0x77) },
                { "scrollbarSlider.activeBackground", Alpha(regular3, 0x99) },
            }
        };
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || _disposed) return;

        _disposed = true;
        SkinManager.Changed -= OnSkinChanged;
        _ = _module?.DisposeAsync();
    }
}
