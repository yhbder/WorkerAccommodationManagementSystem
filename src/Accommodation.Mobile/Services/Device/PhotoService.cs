using Accommodation.Contracts.Common;
using Accommodation.Mobile.Services.Api;
using Microsoft.Maui.Graphics.Platform;

namespace Accommodation.Mobile.Services.Device;

public sealed record CapturedPhoto(string FileName, string ContentType, byte[] Bytes)
{
    public string DataUrl => $"data:{ContentType};base64,{Convert.ToBase64String(Bytes)}";
}

/// <summary>Camera / gallery capture, downscaled to keep uploads small, uploaded as base64 JSON.</summary>
public sealed class PhotoService(AccommodationApiClient api)
{
    private const float MaxEdge = 1600f;
    private const float JpegQuality = 0.8f;

    /// <summary>Returns null when the user cancels. Throws PermissionException when the camera is denied.</summary>
    public async Task<CapturedPhoto?> CaptureAsync(bool preferCamera = true)
    {
        FileResult? file;
        if (preferCamera && MediaPicker.Default.IsCaptureSupported)
            file = await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions { Title = "Photo" });
        else
            file = await MediaPicker.Default.PickPhotoAsync(new MediaPickerOptions { Title = "Photo" });

        if (file is null) return null;

        await using var src = await file.OpenReadAsync();
        var bytes = await DownscaleToJpegAsync(src);
        return new CapturedPhoto(Path.ChangeExtension(file.FileName, ".jpg"), "image/jpeg", bytes);
    }

    public async Task<ApiResult<AttachmentDto>> UploadAsync(CapturedPhoto photo, string entityType, Guid? entityId, CancellationToken ct = default) =>
        await api.UploadPhotoAsync(new UploadPhotoRequest(entityType, entityId, Convert.ToBase64String(photo.Bytes), photo.ContentType, photo.FileName), ct);

    private static async Task<byte[]> DownscaleToJpegAsync(Stream source)
    {
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer);
        buffer.Position = 0;

        try
        {
            using var image = PlatformImage.FromStream(buffer);
            using var resized = image.Width > MaxEdge || image.Height > MaxEdge
                ? image.Downsize(MaxEdge, disposeOriginal: false)
                : image;
            using var output = new MemoryStream();
            resized.Save(output, ImageFormat.Jpeg, JpegQuality);
            return output.ToArray();
        }
        catch
        {
            return buffer.ToArray();        // platform decoder failed: send the original
        }
    }
}
