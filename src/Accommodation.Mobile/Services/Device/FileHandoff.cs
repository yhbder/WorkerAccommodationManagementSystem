namespace Accommodation.Mobile.Services.Device;

/// <summary>
/// Writes a downloaded file under the app cache and hands it to the OS: the share sheet on
/// phones (so it can go to Files, mail, WhatsApp...), the default viewer on desktop windows.
/// </summary>
public static class FileHandoff
{
    public static async Task<string> SaveAsync(string fileName, byte[] bytes)
    {
        var dir = Path.Combine(FileSystem.CacheDirectory, "reports");
        Directory.CreateDirectory(dir);
        var safe = string.Concat(fileName.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)));
        var path = Path.Combine(dir, safe);
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    public static Task HandOffAsync(string path, string title) =>
        DeviceInfo.Current.Idiom == DeviceIdiom.Desktop || DeviceInfo.Current.Platform == DevicePlatform.WinUI
            ? Launcher.Default.OpenAsync(new OpenFileRequest(title, new ReadOnlyFile(path)))
            : Share.Default.RequestAsync(new ShareFileRequest(title, new ShareFile(path)));

    /// <summary>Drop report files older than a day so the cache does not grow forever.</summary>
    public static void Sweep()
    {
        var dir = Path.Combine(FileSystem.CacheDirectory, "reports");
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir))
        {
            try { if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) File.Delete(f); } catch { }
        }
    }
}
