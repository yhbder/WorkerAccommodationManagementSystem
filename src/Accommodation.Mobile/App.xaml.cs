using Accommodation.Mobile.Services.Device;

namespace Accommodation.Mobile;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private readonly CultureService _cultures;

    public App(IServiceProvider services, CultureService cultures)
    {
        _services = services;
        _cultures = cultures;

        // Culture must be applied before the WebView renders its first frame.
        _cultures.ApplyToThreads(_cultures.Current);

        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var page = _services.GetRequiredService<MainPage>();
        page.FlowDirection = CultureService.Flow(_cultures.Current);
        return new Window(page) { Title = "CPC Accommodation" };
    }
}
