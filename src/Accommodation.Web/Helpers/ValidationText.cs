using System.Globalization;

namespace Accommodation.Web.Helpers;

/// <summary>
/// Localized messages for DataAnnotations (which need a static resource-style type).
/// Keep in step with the Validation.* keys in SharedResource.resx.
/// </summary>
public static class ValidationText
{
    private static bool Ar => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    public static string Required => Ar ? "هذا الحقل مطلوب" : "This field is required";
    public static string Email => Ar ? "أدخل بريدًا إلكترونيًا صحيحًا" : "Enter a valid email address";
    public static string MaxLength => Ar ? "النص طويل جدًا" : "The text is too long";
    public static string Range => Ar ? "القيمة خارج النطاق المسموح" : "The value is out of range";
    public static string PasswordLength => Ar ? "كلمة المرور يجب أن تكون 8 أحرف على الأقل" : "The password must be at least 8 characters";
    public static string PasswordsDiffer => Ar ? "كلمتا المرور غير متطابقتين" : "The passwords do not match";
}
