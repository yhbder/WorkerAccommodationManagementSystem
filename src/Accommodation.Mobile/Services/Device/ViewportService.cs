using Microsoft.JSInterop;

namespace Accommodation.Mobile.Services.Device;

/// <summary>Tracks whether the window is at or above Bootstrap's lg breakpoint (tables vs. lists).</summary>
public sealed class ViewportService(IJSRuntime js) : IDisposable
{
    private DotNetObjectReference<ViewportService>? _ref;

    public bool IsWide { get; private set; }
    public bool Initialized { get; private set; }
    public event Action? Changed;

    public async Task InitAsync()
    {
        if (Initialized) return;
        _ref = DotNetObjectReference.Create(this);
        try
        {
            IsWide = await js.InvokeAsync<bool>("app.watchWide", _ref);
            Initialized = true;
            Changed?.Invoke();
        }
        catch { /* JS not available (prerender/thumbnail) */ }
    }

    [JSInvokable]
    public void OnWideChanged(bool wide)
    {
        if (IsWide == wide) return;
        IsWide = wide;
        Changed?.Invoke();
    }

    public void Dispose() => _ref?.Dispose();
}
