using System.Globalization;
using Accommodation.Mobile.Services.Data;
using Microsoft.Extensions.Localization;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// Replaces the resx-backed <see cref="IStringLocalizer{T}"/>: the office's wording from <see cref="TranslationStore"/>
/// wins (the field app's own variant <c>Mobile:Key</c> first, then the shared key), Arabic falls back to English
/// when empty, and a key the store does not hold comes from the embedded .resx exactly as before.
/// </summary>
public sealed class ServerStringLocalizer<T>(TranslationStore store, IStringLocalizerFactory factory) : IStringLocalizer<T>
{
    private readonly IStringLocalizer _inner = factory.Create(typeof(T));

    public LocalizedString this[string name]
    {
        get
        {
            if (store.TryGet("Mobile:" + name, out var e) || store.TryGet(name, out e))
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

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
        _inner.GetAllStrings(includeParentCultures).Select(s => this[s.Name]);
}
