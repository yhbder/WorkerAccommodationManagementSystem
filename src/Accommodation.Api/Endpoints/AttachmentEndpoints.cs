using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Common;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

public static class AttachmentEndpoints
{
    public static IEndpointRouteBuilder MapAttachments(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/attachments").WithTags("Attachments").RequireAuthorization();
        g.MapPost("", UploadAsync).WithSummary("Upload a photo (base64 in JSON). Returns the public URL under /files.");
        g.MapGet("{id:guid}", GetAsync);
        return app;
    }

    private static async Task<IResult> UploadAsync(UploadPhotoRequest request, HttpContext http, AppDbContext db,
        AttachmentStorage storage, TimeProvider clock, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ContentType) || !storage.IsAllowed(request.ContentType))
            throw ApiProblemException.Validation(nameof(request.ContentType), "Unsupported content type.");
        if (string.IsNullOrWhiteSpace(request.EntityType) || request.EntityType.Length > 50)
            throw ApiProblemException.Validation(nameof(request.EntityType), "EntityType is required.");

        byte[] bytes;
        try { bytes = Convert.FromBase64String(request.Base64Content ?? ""); }
        catch (FormatException) { throw ApiProblemException.Validation(nameof(request.Base64Content), "Content is not valid base64."); }
        if (bytes.Length == 0) throw ApiProblemException.Validation(nameof(request.Base64Content), "Content is empty.");
        if (bytes.Length > storage.MaxBytes)
            throw ApiProblemException.Validation(nameof(request.Base64Content), $"File exceeds {storage.MaxBytes / 1024 / 1024} MB.");

        var now = clock.GetUtcNow();
        var attachment = new Attachment
        {
            Id = Guid.NewGuid(),
            EntityType = request.EntityType,
            EntityId = request.EntityId,
            FileName = Path.GetFileName(request.FileName ?? "") is { Length: > 0 } n ? n : "photo",
            ContentType = request.ContentType,
            SizeBytes = bytes.Length,
            UploadedAt = now,
            UploadedByUserId = http.User.UserId()
        };
        attachment.RelativePath = await storage.SaveAsync(attachment.Id, bytes, request.ContentType, request.FileName, now, ct);
        db.Attachments.Add(attachment);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/attachments/{attachment.Id}", attachment.ToDto(storage));
    }

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, AttachmentStorage storage, CancellationToken ct)
    {
        var a = await db.Attachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return a is null ? Results.Problem(title: "Attachment not found", statusCode: 404) : Results.Ok(a.ToDto(storage));
    }
}
