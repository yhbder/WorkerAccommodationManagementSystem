using Microsoft.JSInterop;

namespace Accommodation.Web.Services.Ui;

/// <summary>
/// Per-circuit display preferences. The initial values come from cookies read by App.razor (static SSR)
/// and passed to Routes as root parameters; changes are mirrored back to the browser through JS so the
/// next full page load starts right. Theme is browser-only (localStorage, applied before first paint).
/// </summary>
public sealed class UserPreferences
{
    public bool ShowHijri { get; private set; }
    public string Theme { get; private set; } = "light";

    public event Action? Changed;

    public void Initialize(bool showHijri)
    {
        ShowHijri = showHijri;
    }

    public async Task SetShowHijriAsync(bool value, IJSRuntime js)
    {
        if (ShowHijri == value) return;
        ShowHijri = value;
        try { await js.InvokeVoidAsync("app.setHijri", value); } catch { /* JS not available */ }
        Changed?.Invoke();
    }

    public async Task SetThemeAsync(string theme, IJSRuntime js)
    {
        Theme = theme;
        try { await js.InvokeVoidAsync("app.setTheme", theme); } catch { /* JS not available */ }
        Changed?.Invoke();
    }

    public async Task LoadThemeAsync(IJSRuntime js)
    {
        try { Theme = await js.InvokeAsync<string>("app.getTheme"); } catch { /* defaults */ }
    }
}
