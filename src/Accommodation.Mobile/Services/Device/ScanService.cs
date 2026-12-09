namespace Accommodation.Mobile.Services.Device;

/// <summary>
/// Opens the native ZXing camera page over the WebView and returns the scanned text (or null).
/// Room QR codes carry the public report URL; RoomQr.TryParse extracts the token.
/// </summary>
public sealed class ScanService
{
    /// <summary>ZXing.Net.MAUI has no camera implementation on Windows: the Scan page offers typed entry there instead (D-020).</summary>
    public static bool CameraSupported => DeviceInfo.Current.Platform != DevicePlatform.WinUI;

    public async Task<string?> ScanAsync()
    {
        if (!CameraSupported) return null;
        var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
        if (status != PermissionStatus.Granted)
            status = await Permissions.RequestAsync<Permissions.Camera>();
        if (status != PermissionStatus.Granted) return null;

        return await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var host = Application.Current?.Windows.FirstOrDefault()?.Page;
            if (host is null) return null;

            var page = new ScanPage { FlowDirection = host.FlowDirection };
            await host.Navigation.PushModalAsync(page, animated: true);
            return await page.Result;
        });
    }
}

/// <summary>Understands the room QR payload shared with the API (URL form or bare token).</summary>
public static class RoomQr
{
    public static bool TryParse(string? text, out string token)
    {
        token = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            // e.g. https://host/report/{token} or https://host/r/{token}
            var last = uri.Segments.LastOrDefault()?.Trim('/');
            if (string.IsNullOrEmpty(last)) return false;
            token = Uri.UnescapeDataString(last);
            return true;
        }

        if (text.Length is >= 6 and <= 64 && text.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_'))
        {
            token = text;
            return true;
        }
        return false;
    }
}
