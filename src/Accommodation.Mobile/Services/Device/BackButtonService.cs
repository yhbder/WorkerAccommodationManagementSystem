namespace Accommodation.Mobile.Services.Device;

/// <summary>
/// Bridges the Android hardware/gesture back button into Blazor. Open sheets/modals register a
/// handler that closes them; otherwise the layout's fallback pops a page in the WebView; at a
/// tab root nothing handles it and the OS leaves the app.
/// </summary>
public sealed class BackButtonService
{
    private readonly List<(object owner, Func<bool> handler)> _handlers = [];

    /// <summary>Set by MainLayout: returns true when it navigated back inside the WebView.</summary>
    public Func<bool>? NavigateBackFallback { get; set; }

    public void Register(object owner, Func<bool> handler)
    {
        Unregister(owner);
        _handlers.Add((owner, handler));
    }

    public void Unregister(object owner) => _handlers.RemoveAll(h => ReferenceEquals(h.owner, owner));

    /// <summary>Called on the MAUI UI thread. True = handled, do not exit the app.</summary>
    public bool RaiseBackPressed()
    {
        for (var i = _handlers.Count - 1; i >= 0; i--)
        {
            try { if (_handlers[i].handler()) return true; }
            catch { /* a disposed component: ignore */ }
        }
        return NavigateBackFallback?.Invoke() ?? false;
    }
}
