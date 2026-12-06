using Accommodation.Mobile.Services.Device;

namespace Accommodation.Mobile;

public partial class MainPage : ContentPage
{
    private readonly BackButtonService _back;

    public MainPage(BackButtonService back)
    {
        _back = back;
        InitializeComponent();
    }

    /// <summary>
    /// Android hardware / gesture back. Blazor decides: close an open sheet, pop a page,
    /// or (returning false) let the OS leave the app when we are at a tab root.
    /// </summary>
    protected override bool OnBackButtonPressed() => _back.RaiseBackPressed();
}
