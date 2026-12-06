using System.Globalization;

namespace Accommodation.Mobile.Helpers;

/// <summary>
/// Localized messages for DataAnnotations (which need a static resource-style type).
/// Keep in step with SharedResource.resx keys Validation.*.
/// </summary>
public static class ValidationText
{
    private static bool Ar => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    public static string Required => Ar ? "هذا الحقل مطلوب" : "This field is required";
    public static string Email => Ar ? "أدخل بريدًا إلكترونيًا صحيحًا" : "Enter a valid email address";
    public static string MaxLength => Ar ? "النص طويل جدًا" : "The text is too long";
}
