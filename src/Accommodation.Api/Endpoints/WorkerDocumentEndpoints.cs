using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Workers;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Worker documents (ID / Iqama scans, contracts): stored outside the public attachment folder and streamed only to
/// callers holding Workers.ViewSensitive. Uploading and deleting also need Workers.Edit. The worker's building, when
/// housed, must be in the caller's scope.
/// </summary>
public static class WorkerDocumentEndpoints
{
    public const string EntityType = "WorkerDocument";
    private static readonly string[] Allowed = ["application/pdf", "image/jpeg", "image/png", "image/webp"];

    public static IEndpointRouteBuilder MapWorkerDocuments(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/workers/{id:guid}/documents").WithTags("Workers").RequireAuthorization(Features.WorkersViewSensitive);
        g.MapGet("", ListAsync).WithSummary("The worker's documents (metadata only).");
        g.MapPost("", UploadAsync).RequireAuthorization("Workers.Edit").WithIdempotency()
            .WithSummary("Upload a PDF or image (base64 in JSON), at most the attachment size limit.");
        g.MapGet("{docId:guid}/content", ContentAsync).WithSummary("Streams the file; never served as a static file.");
        g.MapDelete("{docId:guid}", DeleteAsync).RequireAuthorization("Workers.Edit");
        return app;
    }

    private static async Task<IResult> ListAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        await EnsureWorkerAsync(id, db, scope, ct);
        var docs = await db.Attachments.AsNoTracking().Where(a => a.EntityType == EntityType && a.EntityId == id).OrderByDescending(a => a.UploadedAt).ToListAsync(ct);
        var uploaders = docs.Select(d => d.UploadedByUserId).Where(u => u != null).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uploaders.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Ok(docs.Select(d => new WorkerDocumentDto(d.Id, d.FileName, d.ContentType, d.SizeBytes, d.UploadedAt,
            d.UploadedByUserId is { } u ? names.GetValueOrDefault(u) : null)).ToList());
    }

    private static async Task<IResult> UploadAsync(Guid id, UploadWorkerDocumentRequest request, HttpContext http, AppDbContext db, BuildingScope scope,
        AttachmentStorage storage, TimeProvider clock, CancellationToken ct)
    {
        await EnsureWorkerAsync(id, db, scope, ct);
        if (string.IsNullOrWhiteSpace(request.ContentType) || !Allowed.Contains(request.ContentType, StringComparer.OrdinalIgnoreCase))
            throw ApiProblemException.Validation(nameof(request.ContentType), "Documents must be PDF, JPEG, PNG or WebP.");
        var fileName = Path.GetFileName(request.FileName ?? "");
        if (fileName.Length is 0 or > 200) throw ApiProblemException.Validation(nameof(request.FileName), "File name is required (at most 200 characters).");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(request.Base64Content ?? ""); }
        catch (FormatException) { throw ApiProblemException.Validation(nameof(request.Base64Content), "Content is not valid base64."); }
        if (bytes.Length == 0) throw ApiProblemException.Validation(nameof(request.Base64Content), "Content is empty.");
        if (bytes.Length > storage.MaxBytes) throw ApiProblemException.Validation(nameof(request.Base64Content), $"File exceeds {storage.MaxBytes / 1024 / 1024} MB.");

        var now = clock.GetUtcNow();
        var doc = new Attachment
        {
            Id = Guid.NewGuid(), EntityType = EntityType, EntityId = id, FileName = fileName, ContentType = request.ContentType,
            SizeBytes = bytes.Length, UploadedAt = now, UploadedByUserId = http.User.UserId()
        };
        doc.RelativePath = await storage.SavePrivateAsync(doc.Id, bytes, request.ContentType, fileName, now, ct);
        db.Attachments.Add(doc);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/workers/{id}/documents/{doc.Id}/content", new WorkerDocumentDto(doc.Id, doc.FileName, doc.ContentType, doc.SizeBytes, doc.UploadedAt, http.User.DisplayName()));
    }

    private static async Task<IResult> ContentAsync(Guid id, Guid docId, AppDbContext db, BuildingScope scope, AttachmentStorage storage, CancellationToken ct)
    {
        await EnsureWorkerAsync(id, db, scope, ct);
        var doc = await db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == docId && a.EntityType == EntityType && a.EntityId == id, ct)
                  ?? throw ApiProblemException.NotFound("Document not found");
        var path = storage.PrivatePathFor(doc.RelativePath);
        if (!File.Exists(path)) throw ApiProblemException.NotFound("Document file is missing");
        return Results.File(path, doc.ContentType, doc.FileName);
    }

    private static async Task<IResult> DeleteAsync(Guid id, Guid docId, AppDbContext db, BuildingScope scope, AttachmentStorage storage, CancellationToken ct)
    {
        await EnsureWorkerAsync(id, db, scope, ct);
        var doc = await db.Attachments.FirstOrDefaultAsync(a => a.Id == docId && a.EntityType == EntityType && a.EntityId == id, ct)
                  ?? throw ApiProblemException.NotFound("Document not found");
        db.Attachments.Remove(doc);
        await db.SaveChangesAsync(ct);
        try { File.Delete(storage.PrivatePathFor(doc.RelativePath)); } catch (IOException) { /* the row is gone; an orphan file is harmless */ }
        return Results.NoContent();
    }

    private static async Task EnsureWorkerAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        if (!await db.Workers.AnyAsync(w => w.Id == id, ct)) throw ApiProblemException.NotFound("Worker not found");
        var code = await db.Beds.AsNoTracking().Where(b => b.WorkerId == id).Select(b => b.Room.Building.Code).FirstOrDefaultAsync(ct);
        if (code is not null && !scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");
    }
}
