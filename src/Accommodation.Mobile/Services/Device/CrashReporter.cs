using System.Globalization;
using System.Text.Json;
using Accommodation.Contracts.Diagnostics;
using Accommodation.Mobile.Services.Api;
using Accommodation.Mobile.Services.Auth;

namespace Accommodation.Mobile.Services.Device;

/// <summary>
/// Crash capture without a crash-reporting SDK (docs/mobile-distribution.md section 5.1). <see cref="Install"/> hooks
/// the unhandled paths (AppDomain, unobserved tasks, the platform's own handler); each writes one small JSON file
/// under <c>AppDataDirectory/crashes</c> synchronously, because the process may be about to die. Blazor render and
/// event errors reach <see cref="Record"/> through <see cref="Components.Shared.CrashBoundary"/>. On the next start,
/// when somebody is signed in and the device is online, <see cref="UploadPendingAsync"/> posts the files to
/// <c>POST api/client-logs</c> and deletes them on success. Nothing is shown to the user.
/// A file never contains tokens or credentials: version, device, culture, environment, last screen and the exception text.
/// </summary>
public sealed class CrashReporter
{
    public const int MaxFiles = 20;
    private static readonly object WriteGate = new();
    private readonly ApiEnvironmentService _env;
    private readonly AccommodationApiClient _api;
    private readonly AuthSession _session;
    private readonly IConnectivity _net;
    private readonly SemaphoreSlim _uploadGate = new(1, 1);
    private bool _installed;

    public CrashReporter(ApiEnvironmentService env, AccommodationApiClient api, AuthSession session, IConnectivity net)
    {
        _env = env;
        _api = api;
        _session = session;
        _net = net;
        // A server switch wipes everything that belonged to the old server (caches, queue); its crash files go the same way.
        _env.Changed += DeletePending;
    }

    /// <summary>Route the app was showing (set by Routes on every navigation); written into the crash file.</summary>
    public string? LastScreen { get; set; }

    public static string Folder => Path.Combine(FileSystem.AppDataDirectory, "crashes");

    /// <summary>A file written against another server is never posted: it is deleted when found.</summary>
    private sealed record CrashFile(string Environment, ClientLogRequest Report);

    /// <summary>Hooks the unhandled-exception paths once. Call right after the service graph is built.</summary>
    public void Install()
    {
        if (_installed) return;
        _installed = true;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Record(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "unknown"), "AppDomain");
        // Observing is deliberately left alone: the runtime's default (log and continue) is kept; we only take a copy.
        TaskScheduler.UnobservedTaskException += (_, e) => Record(e.Exception, "UnobservedTask");
#if ANDROID
        Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => Record(e.Exception, "Android");
#elif IOS || MACCATALYST
        ObjCRuntime.Runtime.MarshalManagedException += (_, e) => Record(e.Exception, "Apple");
#elif WINDOWS
        // Exceptions thrown on the WinUI dispatcher (XAML, lifecycle) arrive here, not at AppDomain.UnhandledException.
        if (Microsoft.UI.Xaml.Application.Current is { } winui)
            winui.UnhandledException += (_, e) => Record(e.Exception, "WinUI");
#endif
    }

    /// <summary>Writes one crash file now. Safe to call from any thread; never throws.</summary>
    public void Record(Exception exception, string source)
    {
        try
        {
            var file = new CrashFile(_env.Current.Name.ToString(), Build(exception, source));
            var json = JsonSerializer.Serialize(file, ApiJson.Options);
            lock (WriteGate)
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json"), json);
                Trim();
            }
        }
        catch { /* a crash reporter must never be the second crash */ }
    }

    public int PendingCount()
    {
        try { return Directory.Exists(Folder) ? Directory.EnumerateFiles(Folder, "*.json").Count() : 0; }
        catch { return 0; }
    }

    /// <summary>
    /// Posts the pending files, oldest first, through the typed client (bearer, refresh, environment re-targeting).
    /// No-op when offline or signed out. A file the API refuses as malformed is dropped; a transient failure stops
    /// the pass and leaves the rest for the next start.
    /// </summary>
    public async Task UploadPendingAsync(CancellationToken ct = default)
    {
        if (_net.NetworkAccess != NetworkAccess.Internet || !Directory.Exists(Folder)) return;
        if (string.IsNullOrEmpty(await _session.GetAccessTokenAsync())) return;
        if (!await _uploadGate.WaitAsync(0, ct)) return;
        try
        {
            foreach (var path in Directory.EnumerateFiles(Folder, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                CrashFile? crash = null;
                try { crash = JsonSerializer.Deserialize<CrashFile>(await File.ReadAllTextAsync(path, ct), ApiJson.Options); }
                catch (JsonException) { }
                if (crash?.Report is null || !string.Equals(crash.Environment, _env.Current.Name.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(path);                                       // unreadable, or written against another server
                    continue;
                }

                var result = await _api.PostClientLogAsync(crash.Report, ct);
                if (result.Ok || result.Status is 400 or 413) TryDelete(path);   // accepted, or never going to be
                else break;                                                   // offline, 5xx, signed out meanwhile: next start
            }
        }
        catch (OperationCanceledException) { }
        finally { _uploadGate.Release(); }
    }

    private ClientLogRequest Build(Exception exception, string source)
    {
        var header = $"[{source}] culture={CultureInfo.CurrentUICulture.Name} env={_env.Current.Name}";
        var text = $"{header}\n{exception}";
        if (text.Length > ClientLogRequest.MaxExceptionLength) text = text[..ClientLogRequest.MaxExceptionLength];
        return new ClientLogRequest(
            AppInfo.Current.VersionString,
            AppInfo.Current.BuildString,
            DeviceInfo.Current.Platform.ToString(),
            Trim($"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}", 120),
            Trim(DeviceInfo.Current.VersionString, 60),
            DateTimeOffset.UtcNow,
            text,
            Trim(LastScreen, 200));
    }

    private static void Trim()
    {
        var files = Directory.GetFiles(Folder, "*.json").OrderByDescending(f => f, StringComparer.Ordinal).ToList();
        foreach (var old in files.Skip(MaxFiles)) TryDelete(old);
    }

    private void DeletePending()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var f in Directory.EnumerateFiles(Folder, "*.json")) TryDelete(f);
        }
        catch { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* locked; next start */ }
    }

    private static string? Trim(string? value, int max)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) ? null : v.Length > max ? v[..max] : v;
    }
}
