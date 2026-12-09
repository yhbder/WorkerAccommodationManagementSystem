using System.Globalization;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Api.Reports;
using Accommodation.Api.Reports.Renderers;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inquiries;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// The worker inquiry forms of the office app: worker data with the end date of the current bed, and the movement
/// history per worker. One query per form, filtered server-side by employer, nationality and ID / Iqama expiry
/// (with a comparison operator, Between included), serves the on-screen grid (paged JSON) and the PDF / Excel export
/// (the same rows, no paging, headings in the language asked for). Building scope applies as on the workers list:
/// a scoped user sees the workers housed in their buildings and the movements that touched them. National ID is
/// masked without Workers.ViewSensitive. Permissions: Inquiries.View for the grids, Inquiries.Export for the files.
/// </summary>
public static class InquiryEndpoints
{
    private const string View = "Inquiries.View";
    private const string Export = "Inquiries.Export";

    public static IEndpointRouteBuilder MapInquiries(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/inquiries").WithTags("Inquiries");
        g.MapGet("worker-beds", WorkerBedsAsync).RequireAuthorization(View)
            .WithSummary("Workers with their current bed and its end date. Query: employerId, nationality, expiryOp (GreaterThan, LessThan, Equal, LessOrEqual, GreaterOrEqual, NotEqual, Between) + expiryDate [+ expiryTo], search, skip, take.");
        g.MapGet("worker-beds/export", ExportWorkerBedsAsync).RequireAuthorization(Export)
            .WithSummary("The same rows as a file: format=pdf|xlsx|csv (default pdf), lang=en|ar for the headings.")
            .Produces(200, contentType: "application/pdf")
            .Produces(200, contentType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        g.MapGet("worker-movements", WorkerMovementsAsync).RequireAuthorization(View)
            .WithSummary("Movement history per worker, oldest first, paged by worker. Same filters plus workerIds (repeatable).");
        g.MapGet("worker-movements/export", ExportWorkerMovementsAsync).RequireAuthorization(Export)
            .WithSummary("The movement history as a file: format=pdf|xlsx|csv (default pdf), lang=en|ar.")
            .Produces(200, contentType: "application/pdf")
            .Produces(200, contentType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        return app;
    }

    // ---- filters ---------------------------------------------------------------------------------------

    /// <summary>Reads and validates the query; a bad value is a 400 problem naming the field.</summary>
    internal static WorkerInquiryFilter Parse(IQueryCollection q)
    {
        var f = new WorkerInquiryFilter
        {
            EmployerId = Guid(q, "employerId"),
            Nationality = Text(q, "nationality"),
            ExpiryDate = Date(q, "expiryDate"),
            ExpiryTo = Date(q, "expiryTo"),
            Search = Text(q, "search"),
            Lang = Text(q, "lang"),
            Skip = Math.Max(0, Int(q, "skip") ?? 0),
            Take = Math.Clamp(Int(q, "take") ?? 50, 1, 200)
        };
        if (Text(q, "expiryOp") is { } op)
            f.ExpiryOperator = Enum.TryParse<DateOperator>(op, true, out var parsed) ? parsed
                : throw ApiProblemException.Validation("expiryOp", $"Expected one of: {string.Join(", ", Enum.GetNames<DateOperator>())}.");
        foreach (var raw in q["workerIds"])
            foreach (var part in (raw ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                f.WorkerIds.Add(System.Guid.TryParse(part, out var id) ? id : throw ApiProblemException.Validation("workerIds", "Expected GUIDs."));

        if (f.ExpiryOperator is not null && f.ExpiryDate is null) throw ApiProblemException.Validation("expiryDate", "The expiry filter needs a date.");
        if (f.ExpiryOperator == DateOperator.Between && f.ExpiryTo is null) throw ApiProblemException.Validation("expiryTo", "Between needs a second date.");
        if (f.ExpiryOperator == DateOperator.Between && f.ExpiryTo < f.ExpiryDate) throw ApiProblemException.Validation("expiryTo", "The second date must not be before the first.");
        return f;
    }

    private static string? Text(IQueryCollection q, string key) => q.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
    private static Guid? Guid(IQueryCollection q, string key) => Text(q, key) is { } t ? System.Guid.TryParse(t, out var g) ? g : throw ApiProblemException.Validation(key, "Expected a GUID.") : null;
    private static int? Int(IQueryCollection q, string key) => Text(q, key) is { } t ? int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : throw ApiProblemException.Validation(key, "Expected a whole number.") : null;
    private static DateOnly? Date(IQueryCollection q, string key) => Text(q, key) is { } t
        ? DateOnly.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw ApiProblemException.Validation(key, "Expected a date (yyyy-MM-dd).")
        : null;

    /// <summary>The filters every inquiry shares, applied in SQL. The expiry comparison follows SQL semantics: a worker without an expiry date matches only NotEqual.</summary>
    internal static IQueryable<Worker> Apply(IQueryable<Worker> q, WorkerInquiryFilter f)
    {
        if (f.EmployerId is { } employer) q = q.Where(w => w.EmployerId == employer);
        if (f.Nationality is { } nationality) q = q.Where(w => w.Nationality == nationality);
        if (f.Search is { } s) q = q.Where(w => w.FullName.Contains(s) || w.EmployeeNumber.Contains(s));
        if (f.WorkerIds.Count > 0) { var ids = f.WorkerIds; q = q.Where(w => ids.Contains(w.Id)); }
        if (f.ExpiryOperator is { } op)
        {
            var d = f.ExpiryDate!.Value;
            var to = f.ExpiryTo ?? d;
            q = op switch
            {
                DateOperator.GreaterThan => q.Where(w => w.NationalIdExpiry > d),
                DateOperator.LessThan => q.Where(w => w.NationalIdExpiry < d),
                DateOperator.Equal => q.Where(w => w.NationalIdExpiry == d),
                DateOperator.LessOrEqual => q.Where(w => w.NationalIdExpiry <= d),
                DateOperator.GreaterOrEqual => q.Where(w => w.NationalIdExpiry >= d),
                DateOperator.NotEqual => q.Where(w => w.NationalIdExpiry == null || w.NationalIdExpiry != d),
                DateOperator.Between => q.Where(w => w.NationalIdExpiry >= d && w.NationalIdExpiry <= to),
                _ => q
            };
        }
        return q;
    }

    // ---- worker data with bed end date ------------------------------------------------------------------

    // A class with an object initializer (not a positional record): EF Core can only map a later OrderBy(x => x.FullName)
    // back into the projection when the members are assigned by name.
    private sealed class BedRow
    {
        public Guid WorkerId { get; init; }
        public string EmployeeNumber { get; init; } = "";
        public string FullName { get; init; } = "";
        public string? Nationality { get; init; }
        public string NationalId { get; init; } = "";
        public DateOnly? NationalIdExpiry { get; init; }
        public string? Phone { get; init; }
        public string? Category { get; init; }
        public Accommodation.Contracts.WorkShift? Shift { get; init; }
        public DateTimeOffset? CheckedInAt { get; init; }
        public DateOnly? ExpectedCheckOut { get; init; }
        public Guid EmployerId { get; init; }
        public string EmployerCode { get; init; } = "";
        public string EmployerName { get; init; } = "";
        public Guid? BedId { get; init; }
        public string? BedCode { get; init; }
        public Guid? RoomId { get; init; }
        public string? RoomNumber { get; init; }
        public string? FloorName { get; init; }
        public string? BuildingCode { get; init; }
        public string? BuildingName { get; init; }
        public string? SiteCode { get; init; }
        public string? SiteName { get; init; }
        public DateTimeOffset? MovedInAt { get; init; }
    }

    private sealed record ContractInfo(Guid EmployerId, string Number, DateOnly EndDate, ContractUnit Unit, List<Guid> RoomIds);

    private static IQueryable<BedRow> BedRows(AppDbContext db, BuildingScope scope, WorkerInquiryFilter f, bool arabic)
    {
        var beds = db.Beds.AsNoTracking().Where(b => b.WorkerId != null);
        if (!scope.All) { var codes = scope.Codes; beds = beds.Where(b => codes.Contains(b.Room.Building.Code)); }
        var workers = Apply(db.Workers.AsNoTracking().Where(w => w.IsActive), f);
        var all = scope.All;
        return from w in workers
               join b in beds on w.Id equals b.WorkerId into bb
               from b in bb.DefaultIfEmpty()
               where all || b != null
               select new BedRow
               {
                   WorkerId = w.Id, EmployeeNumber = w.EmployeeNumber, FullName = arabic && w.FullNameAr != null && w.FullNameAr != "" ? w.FullNameAr : w.FullName, Nationality = w.Nationality, NationalId = w.NationalId,
                   NationalIdExpiry = w.NationalIdExpiry, Phone = w.Phone, Category = w.Category, Shift = w.Shift, CheckedInAt = w.CheckedInAt, ExpectedCheckOut = w.ExpectedCheckOut,
                   EmployerId = w.EmployerId, EmployerCode = w.Employer.Code, EmployerName = arabic && w.Employer.NameAr != null && w.Employer.NameAr != "" ? w.Employer.NameAr : w.Employer.Name,
                   BedId = b == null ? null : b.Id, BedCode = b == null ? null : b.Code, RoomId = b == null ? null : b.RoomId,
                   RoomNumber = b == null ? null : b.Room.Number, FloorName = b == null ? null : arabic && b.Room.Floor.NameAr != null && b.Room.Floor.NameAr != "" ? b.Room.Floor.NameAr : b.Room.Floor.Name,
                   BuildingCode = b == null ? null : b.Room.Building.Code, BuildingName = b == null ? null : arabic && b.Room.Building.NameAr != null && b.Room.Building.NameAr != "" ? b.Room.Building.NameAr : b.Room.Building.Name,
                   SiteCode = b == null ? null : b.Room.Building.Site.Code, SiteName = b == null ? null : arabic && b.Room.Building.Site.NameAr != null && b.Room.Building.Site.NameAr != "" ? b.Room.Building.Site.NameAr : b.Room.Building.Site.Name,
                   // When the current bed was taken: the executed check-in or transfer into it (the worker's check-in date as a fallback).
                   MovedInAt = b == null ? null : db.Movements.Where(m => m.WorkerId == w.Id && m.ToBedId == b.Id && m.Status == MovementStatus.Executed).Max(m => m.ExecutedAt)
               };
    }

    private static async Task<(List<WorkerBedInquiryRowDto> Rows, int Total)> LoadBedRowsAsync(AppDbContext db, BuildingScope scope, HttpContext http, TimeProvider clock, WorkerInquiryFilter f, bool paged, bool arabic, CancellationToken ct)
    {
        var unmask = http.User.CanViewSensitive();
        var q = BedRows(db, scope, f, arabic);
        var total = await q.CountAsync(ct);
        var ordered = q.OrderBy(x => x.FullName).ThenBy(x => x.EmployeeNumber);
        var rows = await (paged ? ordered.Skip(f.Skip).Take(f.Take) : ordered).ToListAsync(ct);

        // The contract that covers the bed: the employer's contract by specific rooms holding the room, else the
        // employer's contract in force with the latest end date.
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var employerIds = rows.Select(r => r.EmployerId).Distinct().ToList();
        var contracts = employerIds.Count == 0 ? [] : await db.EmployerContracts.AsNoTracking()
            .Where(c => c.IsActive && c.StartDate <= today && c.EndDate >= today && employerIds.Contains(c.EmployerId))
            .Select(c => new ContractInfo(c.EmployerId, c.Number, c.EndDate, c.Unit, c.Rooms.Select(r => r.RoomId).ToList()))
            .ToListAsync(ct);
        var byEmployer = contracts.ToLookup(c => c.EmployerId);

        var result = rows.Select(r =>
        {
            var own = byEmployer[r.EmployerId];
            var contract = (r.RoomId is { } room ? own.FirstOrDefault(c => c.Unit == ContractUnit.SpecificRooms && c.RoomIds.Contains(room)) : null)
                           ?? own.Where(c => c.Unit != ContractUnit.SpecificRooms).OrderByDescending(c => c.EndDate).FirstOrDefault()
                           ?? own.OrderByDescending(c => c.EndDate).FirstOrDefault();
            return new WorkerBedInquiryRowDto(
                r.WorkerId, r.EmployeeNumber, r.FullName, r.Nationality, unmask ? r.NationalId : Mapping.MaskNationalId(r.NationalId), !unmask, r.NationalIdExpiry, r.Phone, r.Category, r.Shift,
                r.EmployerId, r.EmployerCode, r.EmployerName,
                r.BedId, r.SiteCode, r.SiteName, r.BuildingCode, r.BuildingName, r.FloorName, r.RoomNumber, r.BedCode,
                r.BedId is null ? null : r.MovedInAt ?? r.CheckedInAt, r.BedId is null ? null : r.ExpectedCheckOut,
                contract?.Number, contract?.EndDate);
        }).ToList();
        return (result, total);
    }

    private static async Task<IResult> WorkerBedsAsync(HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var f = Parse(http.Request.Query);
        var (rows, total) = await LoadBedRowsAsync(db, scope, http, clock, f, paged: true, arabic: Names.Arabic, ct);
        return Results.Ok(new PagedResult<WorkerBedInquiryRowDto>(rows, total, f.Skip, f.Take));
    }

    private static async Task<IResult> ExportWorkerBedsAsync(string? format, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, ReportCatalog catalog, ReportTexts texts, CancellationToken ct)
    {
        var f = Parse(http.Request.Query);
        var renderer = catalog.Renderer(format);
        var t = await texts.LoadAsync(f.Lang, ct);
        var (rows, _) = await LoadBedRowsAsync(db, scope, http, clock, f, paged: false, arabic: t.IsArabic, ct);

        var doc = new ReportDocument
        {
            Title = t["Inquiry.WorkerBeds"],
            Subtitle = await SubtitleAsync(db, f, t, ct),
            FileStem = "worker-beds",
            GeneratedAt = clock.GetUtcNow(),
            GeneratedBy = http.User.DisplayName(),
            Company = t["CompanyName"],
            RightToLeft = t.IsArabic,
            Labels = t.Labels
        };
        doc.Facts.Add(new(t["Workers"], N(rows.Count)));
        doc.Facts.Add(new(t["Inquiry.WithBed"], N(rows.Count(r => r.BedId is not null))));
        doc.Facts.Add(new(t["Inquiry.WithoutBed"], N(rows.Count(r => r.BedId is null))));
        doc.Facts.Add(new(t["Employers"], N(rows.Select(r => r.EmployerId).Distinct().Count())));
        doc.Facts.Add(new(t["NationalId"], http.User.CanViewSensitive() ? t["Inquiry.Shown"] : t["Inquiry.Masked"]));

        var section = new ReportSection
        {
            Title = t["Workers"],
            Columns =
            [
                new(t["EmployeeNumber"], Width: 1.0), new(t["FullName"], Width: 1.6), new(t["Nationality"], Width: 1.15), new(t["NationalId"], Width: 1.2),
                new(t["NationalIdExpiry"], Width: 1.0, Format: "yyyy-MM-dd"), new(t["Phone"], Width: 1.15), new(t["Category"], Width: 1.0), new(t["Shift"], Width: 0.75),
                new(t["Employer"], Width: 1.4), new(t["Site"], Width: 0.7), new(t["Building"], Width: 0.8), new(t["Floor"], Width: 0.8), new(t["Room"], Width: 0.6), new(t["Bed"], Width: 0.5),
                new(t["Inquiry.BedStart"], Width: 1.0, Format: "yyyy-MM-dd"), new(t["Inquiry.BedEndDate"], Width: 1.0, Format: "yyyy-MM-dd"),
                new(t["ContractNumber"], Width: 1.0), new(t["Inquiry.ContractEnd"], Width: 1.0, Format: "yyyy-MM-dd")
            ]
        };
        foreach (var r in rows)
            section.Rows.Add([r.EmployeeNumber, r.FullName, t.Lookup(LookupKind.Nationality, r.Nationality), r.NationalId, r.NationalIdExpiry, r.Phone,
                t.Lookup(LookupKind.WorkerCategory, r.Category), r.Shift is { } sh ? t.Enum(sh) : null,
                r.EmployerName, r.SiteCode, r.BuildingCode, r.FloorName, r.RoomNumber, r.BedCode, r.BedStart, r.BedEndDate, r.ContractNumber, r.ContractEnd]);
        var footer = new object?[section.Columns.Count];
        footer[0] = t["Total"];
        footer[1] = t.Format("Inquiry.WorkersN", rows.Count);
        section.Footer = footer;
        doc.Sections.Add(section);

        return Results.File(renderer.Render(doc), renderer.ContentType, ReportFormatting.FileName(doc, renderer.Extension));
    }

    // ---- movement history ------------------------------------------------------------------------------

    private sealed record HistoryWorker(Guid Id, string EmployeeNumber, string FullName, string? Nationality, DateOnly? NationalIdExpiry, Guid EmployerId, string EmployerName);

    private sealed record HistoryMovement(Guid Id, Guid WorkerId, string Number, MovementType Type, MovementStatus Status, Guid? FromBedId, string? FromLocation, Guid? ToBedId, string? ToLocation,
        DateTimeOffset RequestedAt, DateTimeOffset? ExecutedAt, string RequestedByName, string? DecidedByName, string? ExecutedByName, string? Reason, string? ExceptionReason);

    /// <summary>Movements the caller may see: every one for a whole-estate user, otherwise those touching a bed in their buildings.</summary>
    private static IQueryable<Movement> ScopedMovements(AppDbContext db, BuildingScope scope)
    {
        var q = db.Movements.AsNoTracking();
        if (scope.All) return q;
        var codes = scope.Codes;
        return q.Where(m => (m.FromBed != null && codes.Contains(m.FromBed.Room.Building.Code)) || (m.ToBed != null && codes.Contains(m.ToBed.Room.Building.Code)));
    }

    private static async Task<WorkerMovementInquiryResultDto> LoadHistoryAsync(AppDbContext db, BuildingScope scope, WorkerInquiryFilter f, bool paged, bool arabic, CancellationToken ct)
    {
        var movements = ScopedMovements(db, scope);
        var workers = Apply(db.Workers.AsNoTracking(), f).Where(w => movements.Any(m => m.WorkerId == w.Id));
        var totalWorkers = await workers.CountAsync(ct);
        var totalMovements = await movements.Where(m => workers.Any(w => w.Id == m.WorkerId)).CountAsync(ct);

        var ordered = workers.OrderBy(w => w.FullName).ThenBy(w => w.EmployeeNumber)
            .Select(w => new HistoryWorker(w.Id, w.EmployeeNumber, arabic && w.FullNameAr != null && w.FullNameAr != "" ? w.FullNameAr : w.FullName, w.Nationality, w.NationalIdExpiry, w.EmployerId, arabic && w.Employer.NameAr != null && w.Employer.NameAr != "" ? w.Employer.NameAr : w.Employer.Name));
        var page = await (paged ? ordered.Skip(f.Skip).Take(f.Take) : ordered).ToListAsync(ct);
        var ids = page.Select(w => w.Id).ToList();
        var items = ids.Count == 0 ? [] : await movements.Where(m => ids.Contains(m.WorkerId))
            .Select(m => new HistoryMovement(m.Id, m.WorkerId, m.Number, m.Type, m.Status, m.FromBedId, m.FromLocation, m.ToBedId, m.ToLocation,
                m.RequestedAt, m.ExecutedAt, m.RequestedByName, m.DecidedByName, m.ExecutedByName, m.Reason, m.ExceptionReason))
            .ToListAsync(ct);
        var byWorker = items.ToLookup(m => m.WorkerId);

        var rows = new List<WorkerMovementInquiryRowDto>(items.Count);
        foreach (var w in page)
        {
            var list = byWorker[w.Id].OrderBy(m => m.ExecutedAt ?? m.RequestedAt).ThenBy(m => m.Number).ToList();
            for (var i = 0; i < list.Count; i++)
            {
                var m = list[i];
                // The stay ended when a later executed movement took the worker out of the bed this one gave; a
                // reservation ends with whatever executed movement came next (its check-in, or its expiry).
                DateTimeOffset? end = null;
                if (m.ToBedId is not null && m.Status == MovementStatus.Executed)
                {
                    var later = list.Skip(i + 1).Where(x => x.Status == MovementStatus.Executed && x.ExecutedAt is not null);
                    end = m.Type == MovementType.Reservation
                        ? later.FirstOrDefault()?.ExecutedAt
                        : later.FirstOrDefault(x => x.FromBedId == m.ToBedId)?.ExecutedAt;
                }
                rows.Add(new WorkerMovementInquiryRowDto(w.Id, w.EmployeeNumber, w.FullName, w.Nationality, w.NationalIdExpiry, w.EmployerId, w.EmployerName,
                    m.Id, m.Number, m.Type, m.Status, m.FromLocation, m.ToLocation, m.ExecutedAt ?? m.RequestedAt, end,
                    m.ExecutedByName ?? m.DecidedByName ?? m.RequestedByName,
                    m.ExceptionReason is null ? m.Reason : string.IsNullOrEmpty(m.Reason) ? m.ExceptionReason : $"{m.Reason} ({m.ExceptionReason})"));
            }
        }
        return new WorkerMovementInquiryResultDto(rows, totalWorkers, totalMovements, f.Skip, f.Take);
    }

    private static async Task<IResult> WorkerMovementsAsync(HttpContext http, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var f = Parse(http.Request.Query);
        return Results.Ok(await LoadHistoryAsync(db, scope, f, paged: true, arabic: Names.Arabic, ct));
    }

    private static async Task<IResult> ExportWorkerMovementsAsync(string? format, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, ReportCatalog catalog, ReportTexts texts, CancellationToken ct)
    {
        var f = Parse(http.Request.Query);
        var renderer = catalog.Renderer(format);
        var t = await texts.LoadAsync(f.Lang, ct);
        var history = await LoadHistoryAsync(db, scope, f, paged: false, arabic: t.IsArabic, ct);

        var doc = new ReportDocument
        {
            Title = t["Inquiry.WorkerMovements"],
            Subtitle = await SubtitleAsync(db, f, t, ct),
            FileStem = "worker-movements",
            GeneratedAt = clock.GetUtcNow(),
            GeneratedBy = http.User.DisplayName(),
            Company = t["CompanyName"],
            RightToLeft = t.IsArabic,
            Labels = t.Labels
        };
        doc.Facts.Add(new(t["Workers"], N(history.TotalWorkers)));
        doc.Facts.Add(new(t["Movements"], N(history.TotalMovements)));
        foreach (var type in Enum.GetValues<MovementType>())
            doc.Facts.Add(new(t.Enum(type), N(history.Items.Count(r => r.Type == type))));

        var section = new ReportSection
        {
            Title = t["Movements"],
            Columns =
            [
                new(t["EmployeeNumber"], Width: 1.0), new(t["FullName"], Width: 1.7), new(t["Employer"], Width: 1.4), new(t["Nationality"], Width: 1.05),
                new(t["Inquiry.MovementNumber"], Width: 1.1), new(t["Type"], Width: 0.9), new(t["Status"], Width: 0.9), new(t["From"], Width: 1.1), new(t["To"], Width: 1.1),
                new(t["Inquiry.Start"], Width: 1.3, Format: "yyyy-MM-dd HH:mm"), new(t["Inquiry.End"], Width: 1.3, Format: "yyyy-MM-dd HH:mm"),
                new(t["RecordedBy"], Width: 1.2), new(t["Reason"], Width: 1.65)
            ]
        };
        foreach (var r in history.Items)
            section.Rows.Add([r.EmployeeNumber, r.FullName, r.EmployerName, t.Lookup(LookupKind.Nationality, r.Nationality), r.MovementNumber, t.Enum(r.Type), t.Enum(r.Status),
                r.FromLocation, r.ToLocation, r.Start, r.End is null && r.ToLocation is not null && r.Status == MovementStatus.Executed ? t["Inquiry.Current"] : r.End,
                r.RecordedBy, r.Reason]);
        var footer = new object?[section.Columns.Count];
        footer[0] = t["Total"];
        footer[1] = t.Format("Inquiry.WorkersN", history.TotalWorkers);
        footer[4] = t.Format("Inquiry.MovementsN", history.TotalMovements);
        section.Footer = footer;
        doc.Sections.Add(section);

        return Results.File(renderer.Render(doc), renderer.ContentType, ReportFormatting.FileName(doc, renderer.Extension));
    }

    // ---- shared -----------------------------------------------------------------------------------------

    /// <summary>The filters in words, for the title block: "Employer: X · Nationality: Y · ID / Iqama expiry ≤ 2026-12-31".</summary>
    private static async Task<string> SubtitleAsync(AppDbContext db, WorkerInquiryFilter f, ReportTextSet t, CancellationToken ct)
    {
        var parts = new List<string>();
        if (f.EmployerId is { } employerId)
        {
            var employer = await db.Employers.AsNoTracking().Where(e => e.Id == employerId).Select(e => new { e.Name, e.NameAr }).FirstOrDefaultAsync(ct);
            parts.Add($"{t["Employer"]}: {(employer is null ? employerId.ToString() : Names.Of(employer.Name, employer.NameAr, t.IsArabic))}");
        }
        if (f.Nationality is { } nationality) parts.Add($"{t["Nationality"]}: {t.Lookup(LookupKind.Nationality, nationality)}");
        if (f.ExpiryOperator is { } op && f.ExpiryDate is { } d)
        {
            var symbol = op switch
            {
                DateOperator.GreaterThan => ">", DateOperator.LessThan => "<", DateOperator.Equal => "=",
                DateOperator.LessOrEqual => "<=", DateOperator.GreaterOrEqual => ">=", DateOperator.NotEqual => "!=", _ => ""
            };
            parts.Add(op == DateOperator.Between
                ? $"{t["NationalIdExpiry"]}: {d:yyyy-MM-dd} – {f.ExpiryTo:yyyy-MM-dd}"
                : $"{t["NationalIdExpiry"]} {symbol} {d:yyyy-MM-dd}");
        }
        if (f.Search is { } s) parts.Add($"{t["Search"]}: {s}");
        if (f.WorkerIds.Count > 0) parts.Add($"{t["Inquiry.SelectedWorkers"]}: {N(f.WorkerIds.Count)}");
        return parts.Count == 0 ? t["Inquiry.AllWorkersInScope"] : string.Join(" · ", parts);
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);
}
