using System.Globalization;
using Accommodation.Web.Services.Ui;

namespace Accommodation.Web.Helpers;

/// <summary>
/// Localized messages for DataAnnotations (which need a static resource-style type). Each one is the Validation.*
/// text of Setup › Localization when the texts are loaded, else the built-in wording below.
/// </summary>
public static class ValidationText
{
    private static bool Ar => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    private static string Text(string key, string en, string ar) => LocalizationStore.Current?.Text("Validation." + key) ?? (Ar ? ar : en);

    public static string Required => Text(nameof(Required), "This field is required", "هذا الحقل مطلوب");
    public static string Email => Text(nameof(Email), "Enter a valid email address", "أدخل بريدًا إلكترونيًا صحيحًا");
    public static string MaxLength => Text(nameof(MaxLength), "The text is too long", "النص طويل جدًا");
    public static string Range => Text(nameof(Range), "The value is out of range", "القيمة خارج النطاق المسموح");
    public static string PasswordLength => Text(nameof(PasswordLength), "The password must be at least 8 characters", "كلمة المرور يجب أن تكون 8 أحرف على الأقل");
    public static string PasswordsDiffer => Text(nameof(PasswordsDiffer), "The passwords do not match", "كلمتا المرور غير متطابقتين");
}
