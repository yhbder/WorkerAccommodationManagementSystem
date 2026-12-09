using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Public;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>Limits for the anonymous QR form (section "PublicForm").</summary>
public sealed class PublicFormOptions
{
    public const string Section = "PublicForm";
    /// <summary>Requests per minute per client address on the public endpoints.</summary>
    public int RequestsPerMinute { get; set; } = 10;
    public int MaxPhotos { get; set; } = 3;
}

/// <summary>
/// The room QR code opens a browser form that reports a fault without an account. These endpoints are anonymous,
/// keyed by the room's opaque QR token, rate limited per client address, and expose nothing about the occupants.
/// A report becomes an ordinary corrective request (status New, reporter "QR: name") that the office triages.
/// </summary>
public static class PublicEndpoints
{
    public const string RateLimitPolicy = "public";

    public static IEndpointRouteBuilder MapPublic(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/public").WithTags("Public QR form").AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
        g.MapGet("rooms/{token}", RoomAsync).WithSummary("Confirms the room behind a QR token: building, room, floor and bed codes.");
        g.MapPost("rooms/{token}/issues", ReportAsync).WithSummary("Reports a fault in the room; returns the request number as a receipt.");
        g.MapGet("maintenance-categories", CategoriesAsync)
            .WithSummary("The active maintenance request categories (Setup list) for the public form's dropdown.");
        g.MapGet("app-version", AppVersion).WithTags("Public QR form", "Client logs")
            .WithSummary("Minimum and latest field-app version and where to get it (section MobileApp). The app checks at start-up; anonymous, same rate limit.");
        return app;
    }

    /// <summary>Read through IOptionsMonitor so a changed appsettings file takes effect without restarting the API.</summary>
    private static IResult AppVersion(Microsoft.Extensions.Options.IOptionsMonitor<MobileAppOptions> options)
    {
        var o = options.CurrentValue;
        return Results.Ok(new AppVersionDto(
            string.IsNullOrWhiteSpace(o.MinimumVersion) ? "1.0" : o.MinimumVersion.Trim(),
            string.IsNullOrWhiteSpace(o.LatestVersion) ? "1.0" : o.LatestVersion.Trim(),
            string.IsNullOrWhiteSpace(o.DownloadUrl) ? null : o.DownloadUrl.Trim(),
            string.IsNullOrWhiteSpace(o.Message) ? null : o.Message.Trim()));
    }

    private static async Task<IResult> CategoriesAsync(AppDbContext db, CancellationToken ct) =>
        Results.Ok(await db.LookupItems.AsNoTracking().Where(x => x.Kind == LookupKind.MaintenanceCategory && x.IsActive)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
            .Select(x => new LookupItemDto(x.Id, x.Kind, x.Code, x.Name, x.NameAr, x.SortOrder, x.IsActive, x.IsBuiltIn, null, null, 0))
            .ToListAsync(ct));

    private static async Task<IResult> RoomAsync(string token, AppDbContext db, CancellationToken ct)
    {
        var room = await FindRoomAsync(token, db, ct);
        return room is null ? Results.Problem(title: "Unknown room code", statusCode: 404) : Results.Ok(ToDto(room));
    }

    private static async Task<IResult> ReportAsync(string token, PublicIssueRequest request, AppDbContext db, AttachmentStorage storage,
        Microsoft.Extensions.Options.IOptions<PublicFormOptions> options, TimeProvider clock, LookupService lookups, CancellationToken ct)
    {
        var category = (await lookups.ResolveAsync(LookupKind.MaintenanceCategory, request.Category, nameof(request.Category), required: true, ct))!;
        // A report that puts a bed under maintenance locks that bed row first (see RowLocks).
        return await db.WithLockedBedsAsync(async c =>
        {
            if (string.IsNullOrWhiteSpace(request.BedCode)) return null;
            var code = request.BedCode.Trim();
            var r = await FindRoomAsync(token, db, c);
            var b = r?.Beds.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
            return b is null ? null : [b.Id];
        }, async _ =>
        {
        var room = await FindRoomAsync(token, db, ct);
        if (room is null) return Results.Problem(title: "Unknown room code", statusCode: 404);

        var description = request.Description?.Trim() ?? "";
        if (description.Length < 5) throw ApiProblemException.Validation(nameof(request.Description), "Describe the problem in at least 5 characters.");
        if (description.Length > 2000) throw ApiProblemException.Validation(nameof(request.Description), "Description must be at most 2000 characters.");
        var name = Trim(request.ReporterName, 120);
        var phone = Trim(request.ReporterPhone, 30);
        if (phone is not null && phone.Any(c => !char.IsDigit(c) && c is not ('+' or ' ' or '-')))
            throw ApiProblemException.Validation(nameof(request.ReporterPhone), "Phone may contain digits, spaces, + and - only.");

        Bed? bed = null;
        if (!string.IsNullOrWhiteSpace(request.BedCode))
        {
            var code = request.BedCode.Trim();
            bed = room.Beds.FirstOrDefault(b => string.Equals(b.Code, code, StringComparison.OrdinalIgnoreCase))
                  ?? throw ApiProblemException.Validation(nameof(request.BedCode), "There is no such bed in this room.");
        }

        var photos = request.Photos ?? [];
        var maxPhotos = Math.Max(0, options.Value.MaxPhotos);
        if (photos.Count > maxPhotos) throw ApiProblemException.Validation(nameof(request.Photos), $"At most {maxPhotos} photos.");
        var decoded = new List<(byte[] Bytes, PublicPhoto Photo)>();
        foreach (var p in photos)
        {
            if (string.IsNullOrWhiteSpace(p.ContentType) || !storage.IsAllowed(p.ContentType) || p.ContentType.StartsWith("application/", StringComparison.OrdinalIgnoreCase))
                throw ApiProblemException.Validation(nameof(request.Photos), "Only JPEG, PNG, WebP or HEIC photos are accepted.");
            byte[] bytes;
            try { bytes = Convert.FromBase64String(p.Base64Content ?? ""); }
            catch (FormatException) { throw ApiProblemException.Validation(nameof(request.Photos), "A photo is not valid base64."); }
            if (bytes.Length == 0 || bytes.Length > storage.MaxBytes)
                throw ApiProblemException.Validation(nameof(request.Photos), $"Each photo must be between 1 byte and {storage.MaxBytes / 1024 / 1024} MB.");
            decoded.Add((bytes, p));
        }

        var now = clock.GetUtcNow();
        var reporter = name is null ? "QR report (anonymous)" : $"QR: {name}";
        var priority = category is MaintenanceCategory.Electrical or MaintenanceCategory.Plumbing ? MaintenancePriority.High : MaintenancePriority.Normal;
        var mr = new MaintenanceRequest
        {
            Id = Guid.NewGuid(),
            BuildingId = room.BuildingId,
            RoomId = room.Id,
            BedId = bed?.Id,
            Category = category,
            Priority = priority,
            Status = MaintenanceStatus.New,
            Description = phone is null ? description : $"{description}\n\nContact: {phone}",
            ReportedByUserId = null,
            ReportedByName = reporter,
            ReportedAt = now,
            DueAt = now + MaintenanceEndpoints.SlaFor(priority),
            AffectsBedAvailability = request.AffectsBed && bed is not null
        };
        mr.Events.Add(MaintenanceEvents.ReportedViaQr(now, reporter));
        if (mr.AffectsBedAvailability && bed is not null && bed.Status is BedStatus.Available or BedStatus.Reserved)
        {
            bed.Status = BedStatus.UnderMaintenance;
            bed.StatusChangedAt = now;
            mr.Events.Add(MaintenanceEvents.BedUnderMaintenance(now, null, reporter, bed.Code));
        }
        db.MaintenanceRequests.Add(mr);

        foreach (var (bytes, p) in decoded)
        {
            var a = new Attachment
            {
                Id = Guid.NewGuid(), EntityType = MaintenanceEndpoints.AttachmentEntity, EntityId = mr.Id,
                FileName = Path.GetFileName(p.FileName ?? "") is { Length: > 0 } n ? n : "photo",
                ContentType = p.ContentType, SizeBytes = bytes.Length, UploadedAt = now, UploadedByUserId = null
            };
            a.RelativePath = await storage.SaveAsync(a.Id, bytes, p.ContentType, p.FileName, now, ct);
            db.Attachments.Add(a);
        }

        await MaintenanceEndpoints.SaveWithNumberAsync(db, [mr], now, ct);
        return Results.Created($"/api/maintenance/{mr.Id}", new PublicIssueReceiptDto(mr.Number, now, room.Building.Code, room.Number, decoded.Count));
        }, ct);
    }

    private static Task<Room?> FindRoomAsync(string token, AppDbContext db, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(token) || token.Length > 64
            ? Task.FromResult<Room?>(null)
            : db.Rooms.Include(r => r.Building).Include(r => r.Floor).Include(r => r.Beds).FirstOrDefaultAsync(r => r.QrToken == token && r.Building.IsActive, ct);

    private static PublicRoomDto ToDto(Room room) =>
        new(room.Building.Code, Names.Of(room.Building.Name, room.Building.NameAr), room.Number, Names.Of(room.Floor.Name, room.Floor.NameAr), room.Beds.OrderBy(b => b.Code).Select(b => b.Code).ToList());

    private static string? Trim(string? value, int max)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) ? null : v.Length > max ? v[..max] : v;
    }
}
