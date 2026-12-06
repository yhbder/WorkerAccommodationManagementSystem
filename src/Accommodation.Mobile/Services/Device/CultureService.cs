using System.Globalization;
using Microsoft.JSInterop;

namespace Accommodation.Mobile.Services.Device;

/// <summary>
/// Culture lives in Preferences and is applied to the thread cultures before the WebView renders.
/// Switching at runtime keeps the MAUI page (only its FlowDirection changes) and reloads the
/// WebView document through JS, so index.html's inline script picks the LTR or RTL Bootstrap build
/// from the localStorage mirror this class keeps in sync and Blazor restarts under the new culture.
/// Verified on Windows: replacing Window.Page from inside a Blazor event handler disposes the
/// renderer that is still running the handler and crashes the app natively, and
/// NavigationManager.NavigateTo(forceLoad: true) does NOT reload the document in a BlazorWebView.
/// </summary>
public sealed class CultureService(IPreferences prefs)
{
    public static readonly CultureInfo[] Supported = [new("en"), new("ar")];

    public CultureInfo Current => new(prefs.Get(AppConfig.PrefCulture, DeviceDefault().Name));

    public bool IsRtl => Current.TextInfo.IsRightToLeft;

    private static CultureInfo DeviceDefault()
    {
        var device = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Supported.FirstOrDefault(c => c.TwoLetterISOLanguageName == device) ?? Supported[0];
    }

    /// <summary>
    /// Sets the process-wide default cultures only. The BlazorWebView renderer hops between
    /// thread-pool threads and CultureInfo.CurrentUICulture is per thread (it does not flow in
    /// .NET Core), so a culture set explicitly on one thread leaks into later renders on that
    /// thread. With no thread ever set explicitly, every thread falls back to these defaults.
    /// </summary>
    public void ApplyToThreads(CultureInfo culture)
    {
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    public static FlowDirection Flow(CultureInfo culture) =>
        culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>Keeps the first-paint mirror (localStorage) aligned with the real culture. Call once after first render.</summary>
    public async Task SyncMirrorAsync(IJSRuntime js)
    {
        var c = Current;
        try { await js.InvokeVoidAsync("app.setDirection", c.TextInfo.IsRightToLeft ? "rtl" : "ltr", c.TwoLetterISOLanguageName); }
        catch { /* JS not ready */ }
    }

    public async Task SwitchAsync(string cultureName, IJSRuntime js)
    {
        if (cultureName == Current.Name) return;
        var culture = new CultureInfo(cultureName);
        prefs.Set(AppConfig.PrefCulture, cultureName);

        // 1. first-paint mirror so the reload loads the right Bootstrap build
        try { await js.InvokeVoidAsync("app.setDirection", culture.TextInfo.IsRightToLeft ? "rtl" : "ltr", culture.TwoLetterISOLanguageName); }
        catch { /* mirror will be rewritten on next start */ }

        // 2. thread cultures (the Blazor renderer runs on the UI thread in Hybrid)
        ApplyToThreads(culture);

        // 3. native chrome direction on the existing page - no page replacement
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            var page = Application.Current?.Windows.FirstOrDefault()?.Page;
            if (page is not null) page.FlowDirection = Flow(culture);
        });

        // 4. real document reload of the WebView: index.html runs again, Blazor restarts
        try { await js.InvokeVoidAsync("app.reload"); }
        catch { /* JS gone (WebView already navigating) - the mirror and prefs are set; next start is correct */ }
    }
}
