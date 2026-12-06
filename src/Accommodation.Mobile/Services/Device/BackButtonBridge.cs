namespace Accommodation.Mobile.Services.Device;

/// <summary>
/// Routes the Android hardware/gesture back into the WebView. Verified on an API 35 emulator:
/// the BlazorWebView does not handle back itself - without a page override the activity is
/// finished on any route. MainPage.OnBackButtonPressed calls RaiseBackPressed; the handler
/// (set by Routes.razor) asks app.systemBack() in wwwroot/js/app.js to pop an open overlay
/// first, then WebView history; only at the start of history is the app sent to the background.
/// </summary>
public sealed class BackButtonBridge
{
    /// <summary>Returns true when the WebView consumed the press (overlay closed or history popped).</summary>
    public Func<Task<bool>>? Handler { get; set; }

    /// <summary>Called on the MAUI UI thread. True = handled, do not let MAUI finish the activity.</summary>
    public bool RaiseBackPressed()
    {
        var handler = Handler;
        if (handler is null) return false;              // Blazor not up yet: default behaviour
        _ = HandleAsync(handler);
        return true;
    }

    private static async Task HandleAsync(Func<Task<bool>> handler)
    {
        bool handled;
        try { handled = await handler(); }
        catch { handled = false; }
        if (!handled) MainThread.BeginInvokeOnMainThread(ExitToHome);
    }

    /// <summary>Android "leave the app" without killing it, like a normal back-out of a task.</summary>
    public static void ExitToHome()
    {
#if ANDROID
        Platform.CurrentActivity?.MoveTaskToBack(true);
#endif
    }
}
