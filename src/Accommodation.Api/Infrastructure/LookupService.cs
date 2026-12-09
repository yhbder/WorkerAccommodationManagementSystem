using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Reads the Setup reference lists for the endpoints that validate a code (a room's type, a worker's nationality
/// and category, a request's category, an asset's make and model) and for the reports that print names instead
/// of codes. A value is accepted when it matches an active item's code or name, case-insensitively, and the
/// canonical code is what gets stored.
/// </summary>
public sealed class LookupService(AppDbContext db)
{
    /// <summary>Where the office maintains each list, for validation messages.</summary>
    public static string ScreenName(LookupKind kind) => kind switch
    {
        LookupKind.Nationality => "Setup › Nationalities",
        LookupKind.WorkerCategory => "Setup › Worker categories",
        LookupKind.RoomType => "Setup › Room types",
        LookupKind.MaintenanceCategory => "Setup › Maintenance request categories",
        LookupKind.AssetManufacturer => "Setup › Asset manufacturers",
        LookupKind.AssetModel => "Setup › Asset models",
        _ => "Setup"
    };

    public static string Label(LookupKind kind) => kind switch
    {
        LookupKind.Nationality => "nationality",
        LookupKind.WorkerCategory => "worker category",
        LookupKind.RoomType => "room type",
        LookupKind.MaintenanceCategory => "maintenance category",
        LookupKind.AssetManufacturer => "manufacturer",
        LookupKind.AssetModel => "model",
        _ => "value"
    };

    /// <summary>Longest code the columns that store this kind accept.</summary>
    public static int MaxCodeLength(LookupKind kind) => kind switch
    {
        LookupKind.Nationality => 60,
        LookupKind.AssetManufacturer or LookupKind.AssetModel => 100,
        _ => 30
    };

    public async Task<LookupSet> SetAsync(LookupKind kind, CancellationToken ct) =>
        new(kind, await db.Set<LookupItem>().AsNoTracking().Include(x => x.Parent).Where(x => x.Kind == kind).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(ct));

    /// <summary>
    /// Validates one value against the list and returns the canonical code (null when the value is empty and the
    /// field is optional). For asset models <paramref name="parentCode"/> is the manufacturer the model must belong to.
    /// </summary>
    public async Task<string?> ResolveAsync(LookupKind kind, string? value, string field, bool required, CancellationToken ct, string? parentCode = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required) throw ApiProblemException.Validation(field, $"{Capital(Label(kind))} is required.");
            return null;
        }
        var set = await SetAsync(kind, ct);
        return set.TryResolve(value, out var code, parentCode) ? code : throw ApiProblemException.Validation(field, set.UnknownMessage(value, parentCode));
    }

    /// <summary>Code → display name for the request culture, every item of the kind, retired ones included, so reports print names.</summary>
    public async Task<Dictionary<string, string>> NamesAsync(LookupKind kind, CancellationToken ct) =>
        await db.Set<LookupItem>().AsNoTracking().Where(x => x.Kind == kind)
            .ToDictionaryAsync(x => x.Code, x => Names.Of(x.Name, x.NameAr), StringComparer.OrdinalIgnoreCase, ct);

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

/// <summary>The items of one kind, loaded once, with the matching the import and the endpoints share.</summary>
public sealed class LookupSet(LookupKind kind, List<LookupItem> items)
{
    public LookupKind Kind { get; } = kind;
    public IReadOnlyList<LookupItem> Items { get; } = items;
    public IEnumerable<LookupItem> Active => Items.Where(x => x.IsActive);

    public LookupItem? Find(string code) => Items.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>Matches an active item by code or by (English or Arabic) name; a model must belong to <paramref name="parentCode"/> when given.</summary>
    public bool TryResolve(string value, out string code, string? parentCode = null)
    {
        var v = value.Trim();
        var candidates = Active.Where(x =>
            string.Equals(x.Code, v, StringComparison.OrdinalIgnoreCase)
            || string.Equals(x.Name, v, StringComparison.OrdinalIgnoreCase)
            || (x.NameAr is not null && string.Equals(x.NameAr, v, StringComparison.OrdinalIgnoreCase))).ToList();
        if (parentCode is not null)
            candidates = candidates.Where(x => string.Equals(x.Parent?.Code, parentCode, StringComparison.OrdinalIgnoreCase)).ToList();
        // A code match wins over a name match when both exist (e.g. an item whose name is another item's code).
        var hit = candidates.FirstOrDefault(x => string.Equals(x.Code, v, StringComparison.OrdinalIgnoreCase)) ?? candidates.FirstOrDefault();
        code = hit?.Code ?? "";
        return hit is not null;
    }

    public string UnknownMessage(string value, string? parentCode = null)
    {
        var where = parentCode is null ? "" : $" of manufacturer {parentCode}";
        var known = Active.Where(x => parentCode is null || string.Equals(x.Parent?.Code, parentCode, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Code).Take(12).ToList();
        var list = known.Count == 0 ? "" : $" Known: {string.Join(", ", known)}{(Active.Count() > known.Count ? ", …" : "")}.";
        return $"Unknown {LookupService.Label(Kind)}{where}: '{value.Trim()}'. Add it under {LookupService.ScreenName(Kind)} first.{list}";
    }
}
