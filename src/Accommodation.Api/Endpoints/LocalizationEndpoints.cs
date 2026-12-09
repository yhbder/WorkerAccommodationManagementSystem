using System.Text.RegularExpressions;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Editable English and Arabic texts. <c>GET api/localization</c> is anonymous (the sign-in page and the public QR
/// form need their labels before anyone is signed in) and answers 304 to a matching <c>If-None-Match</c>, so the
/// apps poll it cheaply. Management lives under <c>api/setup/localization</c>: <c>Setup.View</c> to search,
/// <c>Setup.Edit</c> to change a text or put it back to what the application shipped with.
/// </summary>
public static partial class LocalizationEndpoints
{
    private const string Edit = "Setup.Edit";
    private const string View = "Setup.View";

    public static IEndpointRouteBuilder MapLocalization(this IEndpointRouteBuilder app)
    {
        app.MapGet("api/localization", BundleAsync).WithTags("Setup").AllowAnonymous()
            .WithSummary("Every text in English and Arabic, with an ETag; 304 when nothing changed since If-None-Match.");
        var g = app.MapGroup("api/setup/localization").WithTags("Setup");
        g.MapGet("", SearchAsync).RequireAuthorization(View)
            .WithSummary("Texts by key or by English / Arabic content, paged; optional missingArabic and customized filters.");
        g.MapPut("{key}", UpdateAsync).RequireAuthorization(Edit);
        g.MapPost("{key}/reset", ResetAsync).RequireAuthorization(Edit)
            .WithSummary("Put the text back to what the application shipped with.");
        return app;
    }

    private static async Task<IResult> BundleAsync(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var version = await VersionAsync(db, ct);
        var etag = $"\"{version}\"";
        http.Response.Headers[HeaderNames.CacheControl] = "no-cache";
        if (http.Request.Headers.IfNoneMatch.Any(v => v == etag)) return Results.StatusCode(StatusCodes.Status304NotModified);
        http.Response.Headers[HeaderNames.ETag] = etag;
        var items = await db.LocalizationResources.AsNoTracking().OrderBy(x => x.Key)
            .Select(x => new LocalizationEntryDto(x.Key, x.English, x.Arabic)).ToListAsync(ct);
        return Results.Ok(new LocalizationBundleDto(version, items));
    }

    private static async Task<IResult> SearchAsync(AppDbContext db, CancellationToken ct, string? search = null, bool missingArabic = false, bool customized = false, int skip = 0, int take = 50)
    {
        take = take is <= 0 or > 200 ? 50 : take;
        skip = Math.Max(0, skip);
        var q = db.LocalizationResources.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(x => x.Key.Contains(s) || x.English.Contains(s) || (x.Arabic != null && x.Arabic.Contains(s)));
        }
        if (missingArabic) q = q.Where(x => x.Arabic == null || x.Arabic == "");
        if (customized) q = q.Where(x => x.IsCustomized);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(x => x.Key).Skip(skip).Take(take).Select(x => ToDto(x)).ToListAsync(ct);
        return Results.Ok(new PagedResult<LocalizationResourceDto>(items, total, skip, take));
    }

    private static async Task<IResult> UpdateAsync(string key, SaveLocalizationRequest r, AppDbContext db, CancellationToken ct)
    {
        var row = await db.LocalizationResources.FirstOrDefaultAsync(x => x.Key == key, ct)
                  ?? throw ApiProblemException.NotFound("Text not found");
        var en = (r.English ?? "").Trim();
        var ar = string.IsNullOrWhiteSpace(r.Arabic) ? null : r.Arabic.Trim();
        if (en.Length == 0 && row.DefaultEnglish.Length > 0) throw ApiProblemException.Validation(nameof(r.English), "The English text is required; it is what Arabic falls back to.");
        if (en.Length > 4000) throw ApiProblemException.Validation(nameof(r.English), "The English text must be at most 4000 characters.");
        if (ar is { Length: > 4000 }) throw ApiProblemException.Validation(nameof(r.Arabic), "The Arabic text must be at most 4000 characters.");
        foreach (var placeholder in Placeholders(row.DefaultEnglish))
        {
            if (!en.Contains(placeholder)) throw ApiProblemException.Validation(nameof(r.English), $"Keep the placeholder {placeholder}; the application fills it in.");
            if (ar is not null && !ar.Contains(placeholder)) throw ApiProblemException.Validation(nameof(r.Arabic), $"Keep the placeholder {placeholder}; the application fills it in.");
        }
        row.English = en;
        row.Arabic = ar;
        row.IsCustomized = en != row.DefaultEnglish || ar != row.DefaultArabic;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(row));
    }

    private static async Task<IResult> ResetAsync(string key, AppDbContext db, CancellationToken ct)
    {
        var row = await db.LocalizationResources.FirstOrDefaultAsync(x => x.Key == key, ct)
                  ?? throw ApiProblemException.NotFound("Text not found");
        row.English = row.DefaultEnglish;
        row.Arabic = row.DefaultArabic;
        row.IsCustomized = false;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(row));
    }

    /// <summary>Changes with every edit and every seeding, so clients can compare it with what they hold.</summary>
    private static async Task<string> VersionAsync(AppDbContext db, CancellationToken ct)
    {
        var stats = await db.LocalizationResources.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Modified = g.Max(x => x.ModifiedOnUtc), Created = g.Max(x => x.CreatedOnUtc) })
            .FirstOrDefaultAsync(ct);
        if (stats is null) return "0";
        var latest = stats.Modified is { } m && m > stats.Created ? m : stats.Created;
        return $"{stats.Count}-{latest.Ticks}";
    }

    private static IEnumerable<string> Placeholders(string text) => PlaceholderPattern().Matches(text).Select(m => m.Value).Distinct();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderPattern();

    private static LocalizationResourceDto ToDto(LocalizationResource x) =>
        new(x.Key, x.English, x.Arabic, x.DefaultEnglish, x.DefaultArabic, x.IsCustomized, x.ModifiedOnUtc);
}
