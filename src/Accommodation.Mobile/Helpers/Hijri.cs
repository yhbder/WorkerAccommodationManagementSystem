using System.Globalization;

namespace Accommodation.Mobile.Helpers;

/// <summary>Umm al-Qura (Saudi civil) Hijri formatting. Gregorian stays the primary date everywhere.</summary>
public static class Hijri
{
    private static readonly UmAlQuraCalendar Cal = new();

    private static readonly string[] MonthsAr =
    [
        "محرم", "صفر", "ربيع الأول", "ربيع الآخر", "جمادى الأولى", "جمادى الآخرة",
        "رجب", "شعبان", "رمضان", "شوال", "ذو القعدة", "ذو الحجة"
    ];

    private static readonly string[] MonthsEn =
    [
        "Muharram", "Safar", "Rabi' I", "Rabi' II", "Jumada I", "Jumada II",
        "Rajab", "Sha'ban", "Ramadan", "Shawwal", "Dhu al-Qi'dah", "Dhu al-Hijjah"
    ];

    public static bool IsSupported(DateTime d) => d >= Cal.MinSupportedDateTime && d <= Cal.MaxSupportedDateTime;

    public static string Format(DateTime d, CultureInfo? culture = null)
    {
        if (!IsSupported(d)) return "";
        culture ??= CultureInfo.CurrentUICulture;
        var arabic = culture.TwoLetterISOLanguageName == "ar";
        int y = Cal.GetYear(d), m = Cal.GetMonth(d), day = Cal.GetDayOfMonth(d);
        var months = arabic ? MonthsAr : MonthsEn;
        return arabic ? $"{day} {months[m - 1]} {y} هـ" : $"{day} {months[m - 1]} {y} AH";
    }

    public static string Format(DateOnly d, CultureInfo? culture = null) => Format(d.ToDateTime(TimeOnly.MinValue), culture);
    public static string Format(DateTimeOffset d, CultureInfo? culture = null) => Format(d.LocalDateTime, culture);
}
