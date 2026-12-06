using ZXing.Net.Maui;

namespace Accommodation.Mobile;

public partial class ScanPage : ContentPage
{
    private readonly TaskCompletionSource<string?> _tcs = new();
    private bool _done;

    public Task<string?> Result => _tcs.Task;

    public ScanPage()
    {
        InitializeComponent();
        Reader.Options = new BarcodeReaderOptions
        {
            Formats = BarcodeFormats.TwoDimensional,
            AutoRotate = true,
            Multiple = false
        };
    }

    private void OnBarcodesDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        var text = e.Results.FirstOrDefault()?.Value;
        if (string.IsNullOrWhiteSpace(text) || _done) return;
        _done = true;
        Reader.IsDetecting = false;

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try { Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(40)); } catch { }
            _tcs.TrySetResult(text);
            await Navigation.PopModalAsync();
        });
    }

    private async void OnCancel(object? sender, EventArgs e)
    {
        if (_done) return;
        _done = true;
        _tcs.TrySetResult(null);
        await Navigation.PopModalAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        OnCancel(this, EventArgs.Empty);
        return true;
    }
}
