using Microsoft.Extensions.Options;

namespace Accommodation.Api.Infrastructure;

public sealed class AttachmentOptions
{
    public const string Section = "Attachments";
    /// <summary>Folder on disk; relative paths are resolved against the content root.</summary>
    public string RootPath { get; set; } = "App_Data/attachments";
    /// <summary>Public request path the folder is served from.</summary>
    public string RequestPath { get; set; } = "/files";
    public int MaxSizeMb { get; set; } = 10;
    public string[] AllowedContentTypes { get; set; } = ["image/jpeg", "image/png", "image/webp", "image/heic", "application/pdf"];
}

/// <summary>Stores uploaded photos under RootPath/yyyy/MM/{id}.{ext} and builds their public URL.</summary>
public sealed class AttachmentStorage(IOptions<AttachmentOptions> options, IHostEnvironment env)
{
    private readonly AttachmentOptions _opt = options.Value;

    public string RootFullPath => Path.IsPathRooted(_opt.RootPath)
        ? _opt.RootPath
        : Path.GetFullPath(Path.Combine(env.ContentRootPath, _opt.RootPath));

    public string RequestPath => _opt.RequestPath.TrimEnd('/');
    /// <summary>Sibling of the public folder that the static-file middleware never serves: worker documents live here and are streamed through an authorised endpoint.</summary>
    public string PrivateRootFullPath => RootFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "-private";
    public long MaxBytes => _opt.MaxSizeMb * 1024L * 1024L;

    public bool IsAllowed(string contentType) =>
        _opt.AllowedContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase);

    public static string ExtensionFor(string contentType, string? fileName)
    {
        var fromName = Path.GetExtension(fileName ?? "");
        if (!string.IsNullOrEmpty(fromName) && fromName.Length <= 5) return fromName.ToLowerInvariant();
        return contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "image/heic" => ".heic",
            "application/pdf" => ".pdf",
            _ => ".bin"
        };
    }

    public async Task<string> SaveAsync(Guid id, byte[] content, string contentType, string? fileName, DateTimeOffset now, CancellationToken ct)
    {
        var relative = Path.Combine(now.Year.ToString("0000"), now.Month.ToString("00"), id.ToString("N") + ExtensionFor(contentType, fileName));
        var full = Path.Combine(RootFullPath, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, content, ct);
        return relative.Replace('\\', '/');
    }

    public async Task<string> SavePrivateAsync(Guid id, byte[] content, string contentType, string? fileName, DateTimeOffset now, CancellationToken ct)
    {
        var relative = Path.Combine(now.Year.ToString("0000"), now.Month.ToString("00"), id.ToString("N") + ExtensionFor(contentType, fileName));
        var full = Path.Combine(PrivateRootFullPath, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, content, ct);
        return relative.Replace('\\', '/');
    }

    public string PrivatePathFor(string relativePath) => Path.Combine(PrivateRootFullPath, relativePath);

    /// <summary>Relative URL on the API host; clients resolve it against the API base address.</summary>
    public string UrlFor(string relativePath) => $"{RequestPath}/{relativePath.Replace('\\', '/')}";
}
