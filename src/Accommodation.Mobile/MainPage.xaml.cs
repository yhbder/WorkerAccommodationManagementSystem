using Accommodation.Mobile.Services.Device;

namespace Accommodation.Mobile;

public partial class MainPage : ContentPage
{
    private readonly BackButtonBridge _back;

    public MainPage(BackButtonBridge back)
    {
        _back = back;
        InitializeComponent();

#if ANDROID
        // Android's WebView reports env(safe-area-inset-*) as 0, so the CSS cannot keep content
        // clear of the status bar and the gesture bar. Let MAUI inset the page instead.
        // iOS keeps UseSafeArea="False" + CSS env() (set in MainPage.xaml).
        SafeAreaEdges = new SafeAreaEdges(SafeAreaRegions.Container);
#endif
    }

    /// <summary>
    /// Android hardware / gesture back. The WebView decides (close an open sheet, pop history);
    /// at the start of history the app is moved to the background. See BackButtonBridge.
    /// </summary>
    protected override bool OnBackButtonPressed() => _back.RaiseBackPressed() || base.OnBackButtonPressed();
}
