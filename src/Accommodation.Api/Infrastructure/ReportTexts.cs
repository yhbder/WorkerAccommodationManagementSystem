using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Reports.Renderers;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// The texts a server-rendered file (an inquiry's PDF or Excel export) prints in the user's language. They are the
/// office app's own resource keys read from <c>LocalizationResources</c>, so whatever the office edited under
/// Setup › Localization is what the file shows; a key the table does not hold yet comes from the embedded .resx,
/// and Arabic falls back to English. The Setup lists (nationalities, worker categories) come along so codes print
/// as names, Arabic ones under "ar".
/// </summary>
public sealed class ReportTexts(AppDbContext db)
{
    private static readonly Lazy<Dictionary<string, string>> ShippedEn = new(() => LocalizationSeeder.Parse("Accommodation.Api.Localization.Web.en.resx"));
    private static readonly Lazy<Dictionary<string, string>> ShippedAr = new(() => LocalizationSeeder.Parse("Accommodation.Api.Localization.Web.ar.resx"));

    public async Task<ReportTextSet> LoadAsync(string? lang, CancellationToken ct)
    {
        var arabic = string.Equals(lang, "ar", StringComparison.OrdinalIgnoreCase);
        var rows = await db.LocalizationResources.AsNoTracking()
            .Where(x => !x.Key.StartsWith(LocalizationSeeder.MobilePrefix))
            .Select(x => new { x.Key, x.English, x.Arabic }).ToListAsync(ct);
        var en = new Dictionary<string, string>(ShippedEn.Value, StringComparer.Ordinal);
        var ar = new Dictionary<string, string>(ShippedAr.Value, StringComparer.Ordinal);
        foreach (var r in rows)
        {
            en[r.Key] = r.English;
            if (!string.IsNullOrEmpty(r.Arabic)) ar[r.Key] = r.Arabic; else ar.Remove(r.Key);
        }
        var lookups = await db.LookupItems.AsNoTracking()
            .Where(x => x.Kind == LookupKind.Nationality || x.Kind == LookupKind.WorkerCategory)
            .Select(x => new LookupName(x.Kind, x.Code, x.Name, x.NameAr)).ToListAsync(ct);
        return new ReportTextSet(arabic, en, ar, lookups);
    }

    public sealed record LookupName(LookupKind Kind, string Code, string Name, string? NameAr);
}

public sealed class ReportTextSet(bool arabic, Dictionary<string, string> en, Dictionary<string, string> ar, List<ReportTexts.LookupName> lookups)
{
    public bool IsArabic => arabic;
    public string Lang => arabic ? "ar" : "en";

    /// <summary>The text for a key: Arabic when asked for and translated, else English, else the key itself.</summary>
    public string this[string key] =>
        arabic && ar.TryGetValue(key, out var a) && a.Length > 0 ? a : en.GetValueOrDefault(key, key);

    public string Format(string key, params object?[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, this[key], args);

    /// <summary>"MovementType.CheckIn" and the like; the English words of the member when no resource exists.</summary>
    public string Enum(System.Enum value)
    {
        var key = $"{value.GetType().Name}.{value}";
        return en.ContainsKey(key) ? this[key] : ReportFormatting.Label(value);
    }

    /// <summary>The Setup name of a code (Arabic under "ar" when the office gave one); the code itself when unknown.</summary>
    public string? Lookup(LookupKind kind, string? code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        var item = lookups.FirstOrDefault(x => x.Kind == kind && string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
        if (item is null) return code;
        return arabic && !string.IsNullOrWhiteSpace(item.NameAr) ? item.NameAr : item.Name;
    }

    public Accommodation.Api.Reports.ReportLabels Labels => new(this["Report.Generated"], this["Report.By"], this["Report.Page"], this["Report.Of"], this["Report.NoRows"], this["Summary"]);
}
