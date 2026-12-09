using System.Globalization;
using Microsoft.Extensions.Localization;

namespace Accommodation.Web.Services.Ui;

/// <summary>
/// Replaces the resx-backed <see cref="IStringLocalizer{T}"/>: a key found in <see cref="LocalizationStore"/> (the
/// texts edited under Setup › Localization) wins, Arabic falls back to the English text when it is empty, and a key
/// the store does not know comes from the embedded .resx exactly as before, so a label is never blank.
/// </summary>
public sealed class DbStringLocalizer<T>(LocalizationStore store, IStringLocalizerFactory factory) : IStringLocalizer<T>
{
    private readonly IStringLocalizer _inner = factory.Create(typeof(T));

    public LocalizedString this[string name]
    {
        get
        {
            if (store.TryGet(name, out var e))
            {
                var ar = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
                return new LocalizedString(name, ar && !string.IsNullOrEmpty(e.Ar) ? e.Ar : e.En, resourceNotFound: false);
            }
            return _inner[name];
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var s = this[name];
            if (s.ResourceNotFound) return _inner[name, arguments];
            try { return new LocalizedString(name, string.Format(CultureInfo.CurrentCulture, s.Value, arguments), resourceNotFound: false); }
            catch (FormatException) { return s; }
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in _inner.GetAllStrings(includeParentCultures))
        {
            seen.Add(s.Name);
            yield return this[s.Name];
        }
    }
}
