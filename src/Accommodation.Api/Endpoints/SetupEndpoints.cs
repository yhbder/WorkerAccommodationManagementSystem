using System.Text.RegularExpressions;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// The reference lists under Setup: nationalities, worker categories, room types, maintenance request categories,
/// asset manufacturers and asset models. Every signed-in user may read them (the apps fill their dropdowns and
/// translate codes from them); changing them needs Setup.Edit, deleting Setup.Delete. A code is fixed once created;
/// built-in items (the codes the API gives behaviour to) and items in use can be retired but not deleted.
/// </summary>
public static partial class SetupEndpoints
{
    private const string Edit = "Setup.Edit";
    private const string Delete = "Setup.Delete";

    public static IEndpointRouteBuilder MapSetup(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/setup/lookups").WithTags("Setup");
        g.MapGet("", ListAllAsync).RequireAuthorization()
            .WithSummary("Every reference list, retired items included, for the clients' dropdowns and labels.");
        g.MapGet("{kind}", ListAsync).RequireAuthorization()
            .WithSummary("One reference list with how many rows use each item.");
        g.MapPost("{kind}", CreateAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("{kind}/{id:guid}", UpdateAsync).RequireAuthorization(Edit);
        g.MapDelete("{kind}/{id:guid}", DeleteAsync).RequireAuthorization(Delete)
            .WithSummary("Delete an item nobody uses; built-in items are retired instead.");
        return app;
    }

    private static async Task<IResult> ListAllAsync(AppDbContext db, CancellationToken ct)
    {
        var items = await db.LookupItems.AsNoTracking().Include(x => x.Parent)
            .OrderBy(x => x.Kind).ThenBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(ct);
        return Results.Ok(items.Select(x => ToDto(x, 0)).ToList());
    }

    private static async Task<IResult> ListAsync(string kind, AppDbContext db, CancellationToken ct)
    {
        var k = ParseKind(kind);
        var items = await db.LookupItems.AsNoTracking().Include(x => x.Parent).Where(x => x.Kind == k)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(ct);
        var usage = await UsageAsync(k, db, ct);
        return Results.Ok(items.Select(x => ToDto(x, UsageOf(x, usage))).ToList());
    }

    private static async Task<IResult> CreateAsync(string kind, SaveLookupItemRequest r, AppDbContext db, CancellationToken ct)
    {
        var k = ParseKind(kind);
        var code = ValidateCode(k, r.Code);
        if (await db.LookupItems.AnyAsync(x => x.Kind == k && x.Code == code, ct))
            throw ApiProblemException.Conflict("Code already exists", $"{LookupService.ScreenName(k)} already has an item with code {code}.");
        var item = new LookupItem { Id = Guid.NewGuid(), Kind = k, Code = code, IsBuiltIn = false };
        await ApplyAsync(item, r, db, ct);
        db.LookupItems.Add(item);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/setup/lookups/{k}/{item.Id}", ToDto(item, 0));
    }

    private static async Task<IResult> UpdateAsync(string kind, Guid id, SaveLookupItemRequest r, AppDbContext db, CancellationToken ct)
    {
        var k = ParseKind(kind);
        var item = await db.LookupItems.Include(x => x.Parent).FirstOrDefaultAsync(x => x.Id == id && x.Kind == k, ct)
                   ?? throw ApiProblemException.NotFound("Item not found");
        await ApplyAsync(item, r, db, ct);
        await db.SaveChangesAsync(ct);
        var usage = await UsageAsync(k, db, ct);
        return Results.Ok(ToDto(item, UsageOf(item, usage)));
    }

    private static async Task<IResult> DeleteAsync(string kind, Guid id, AppDbContext db, CancellationToken ct)
    {
        var k = ParseKind(kind);
        var item = await db.LookupItems.FirstOrDefaultAsync(x => x.Id == id && x.Kind == k, ct)
                   ?? throw ApiProblemException.NotFound("Item not found");
        if (item.IsBuiltIn)
            throw ApiProblemException.Conflict("Built-in item cannot be deleted", $"{item.Code} is part of the system; retire it instead so it no longer appears in lists.");
        var used = UsageOf(item, await UsageAsync(k, db, ct));
        if (used > 0)
            throw ApiProblemException.Conflict("Item is in use", $"{used} row(s) use {item.Code}; retire it instead, or change those rows first.");
        if (k == LookupKind.AssetManufacturer && await db.LookupItems.AnyAsync(x => x.ParentId == item.Id, ct))
            throw ApiProblemException.Conflict("Manufacturer has models", $"Delete or move the models of {item.Code} first.");
        db.LookupItems.Remove(item);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    // ---- rules ----------------------------------------------------------------------------------------

    private static async Task ApplyAsync(LookupItem item, SaveLookupItemRequest r, AppDbContext db, CancellationToken ct)
    {
        var name = r.Name?.Trim() ?? "";
        if (name.Length is 0 or > 100) throw ApiProblemException.Validation(nameof(r.Name), "Name is required (at most 100 characters).");
        var nameAr = string.IsNullOrWhiteSpace(r.NameAr) ? null : r.NameAr.Trim();
        if (nameAr is { Length: > 100 }) throw ApiProblemException.Validation(nameof(r.NameAr), "Arabic name must be at most 100 characters.");
        if (r.SortOrder is < 0 or > 100000) throw ApiProblemException.Validation(nameof(r.SortOrder), "Sort order must be between 0 and 100000.");

        if (item.Kind == LookupKind.AssetModel)
        {
            var parent = r.ParentId is { } pid
                ? await db.LookupItems.FirstOrDefaultAsync(x => x.Id == pid && x.Kind == LookupKind.AssetManufacturer, ct)
                : null;
            if (parent is null) throw ApiProblemException.Validation(nameof(r.ParentId), "Choose the manufacturer the model belongs to.");
            if (item.ParentId is { } current && current != parent.Id && item.Id != Guid.Empty
                && await db.Assets.AnyAsync(a => a.Model == item.Code, ct))
                throw ApiProblemException.Conflict("Model is in use", $"Assets are registered with model {item.Code}; it cannot move to another manufacturer.");
            item.ParentId = parent.Id;
            item.Parent = parent;
        }
        else if (r.ParentId is not null)
            throw ApiProblemException.Validation(nameof(r.ParentId), "Only asset models belong to a parent item.");

        item.Name = name;
        item.NameAr = nameAr;
        item.SortOrder = r.SortOrder;
        item.IsActive = r.IsActive;
    }

    /// <summary>
    /// The three built-in kinds are stored in 30-character columns and used in resource keys and query strings, so
    /// their codes are single words; the free lists take any text up to their column's length.
    /// </summary>
    private static string ValidateCode(LookupKind kind, string? raw)
    {
        var code = raw?.Trim() ?? "";
        var max = LookupService.MaxCodeLength(kind);
        if (code.Length is 0 || code.Length > max)
            throw ApiProblemException.Validation("Code", $"Code is required (at most {max} characters).");
        if (kind is LookupKind.RoomType or LookupKind.WorkerCategory or LookupKind.MaintenanceCategory && !WordCode().IsMatch(code))
            throw ApiProblemException.Validation("Code", "Code must be one word of letters, digits, '-' or '_' starting with a letter (e.g. PestControl).");
        return code;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]*$")]
    private static partial Regex WordCode();

    private static LookupKind ParseKind(string kind) =>
        Enum.TryParse<LookupKind>(kind, ignoreCase: true, out var k) && Enum.IsDefined(k) ? k : throw ApiProblemException.NotFound("Unknown list");

    /// <summary>Rows per code for the kind (case-insensitive keys, like the database collation).</summary>
    private static async Task<Dictionary<string, int>> UsageAsync(LookupKind kind, AppDbContext db, CancellationToken ct)
    {
        var pairs = kind switch
        {
            LookupKind.Nationality => await db.Workers.Where(w => w.Nationality != null).GroupBy(w => w.Nationality!).Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct),
            LookupKind.WorkerCategory => await db.Workers.Where(w => w.Category != null).GroupBy(w => w.Category!).Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct),
            LookupKind.RoomType => await db.Rooms.GroupBy(r => r.Type).Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct),
            LookupKind.MaintenanceCategory => (await db.MaintenanceRequests.GroupBy(m => m.Category).Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct))
                .Concat(await db.PreventivePlans.GroupBy(p => p.Category).Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct)).ToList(),
            LookupKind.AssetManufacturer => await db.Assets.Where(a => a.Manufacturer != null).GroupBy(a => a.Manufacturer!).Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct),
            LookupKind.AssetModel => await db.Assets.Where(a => a.Model != null).GroupBy(a => a.Model!).Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct),
            _ => []
        };
        var usage = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pairs) usage[p.Code] = usage.GetValueOrDefault(p.Code) + p.Count;
        return usage;
    }

    private static int UsageOf(LookupItem item, Dictionary<string, int> usage) => usage.GetValueOrDefault(item.Code);

    private static LookupItemDto ToDto(LookupItem x, int usage) =>
        new(x.Id, x.Kind, x.Code, x.Name, x.NameAr, x.SortOrder, x.IsActive, x.IsBuiltIn, x.ParentId, x.Parent?.Code, usage);
}
