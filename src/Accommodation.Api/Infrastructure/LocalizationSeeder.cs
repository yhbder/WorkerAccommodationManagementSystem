using System.Reflection;
using System.Xml.Linq;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Loads the apps' resource files (embedded in this assembly at build time, see the project file) into
/// <c>LocalizationResources</c> at every start-up: a key the table does not have is added with the shipped texts;
/// a row the office never edited follows the shipped texts when a release changes them; an edited row keeps its
/// texts and only its "default" columns move. Office keys come first; a field-app key with a different English
/// text is stored as <c>Mobile:Key</c> so each app keeps its own wording until the office unifies them.
/// </summary>
public sealed class LocalizationSeeder(AppDbContext db, ILogger<LocalizationSeeder> log)
{
    public const string MobilePrefix = "Mobile:";

    public async Task SeedAsync(CancellationToken ct = default)
    {
        var web = Load("Web");
        var mobile = Load("Mobile");
        var rows = await db.LocalizationResources.ToDictionaryAsync(x => x.Key, StringComparer.Ordinal, ct);
        int added = 0, refreshed = 0;

        void Apply(string key, string en, string? ar)
        {
            if (!rows.TryGetValue(key, out var row))
            {
                row = new LocalizationResource { Id = Guid.NewGuid(), Key = key, English = en, Arabic = ar, DefaultEnglish = en, DefaultArabic = ar };
                db.LocalizationResources.Add(row);
                rows[key] = row;
                added++;
                return;
            }
            if (row.DefaultEnglish == en && row.DefaultArabic == ar) return;
            row.DefaultEnglish = en;
            row.DefaultArabic = ar;
            if (!row.IsCustomized) { row.English = en; row.Arabic = ar; }
            refreshed++;
        }

        foreach (var (key, en) in web.En)
            Apply(key, en, web.Ar.GetValueOrDefault(key));
        foreach (var (key, en) in mobile.En)
        {
            var ar = mobile.Ar.GetValueOrDefault(key);
            if (web.En.TryGetValue(key, out var webEn) && webEn != en) Apply(MobilePrefix + key, en, ar);
            else if (!web.En.ContainsKey(key)) Apply(key, en, ar);
        }

        if (added + refreshed > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("Localization: {Added} text(s) added, {Refreshed} default(s) refreshed", added, refreshed);
        }
    }

    private static (Dictionary<string, string> En, Dictionary<string, string> Ar) Load(string app) =>
        (Parse($"Accommodation.Api.Localization.{app}.en.resx"), Parse($"Accommodation.Api.Localization.{app}.ar.resx"));

    /// <summary>The data elements of a .resx, in file order; empty values are kept (an intentionally blank label).</summary>
    public static Dictionary<string, string> Parse(string resourceName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException($"Embedded resource {resourceName} is missing; check the project file.");
        var doc = XDocument.Load(stream);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var data in doc.Root!.Elements("data"))
        {
            var name = (string?)data.Attribute("name");
            if (string.IsNullOrEmpty(name) || data.Attribute("type") is not null || data.Attribute("mimetype") is not null) continue;
            result[name] = data.Element("value")?.Value ?? "";
        }
        return result;
    }
}
