namespace Accommodation.Mobile.Helpers;

/// <summary>
/// Direction of a line that mixes a code (always left-to-right) with free text the user typed in either language
/// (dry-run defect D-024). dir="auto" on the text alone is not enough: inside an Arabic page the code, the separator
/// and an English sentence are laid out right-to-left as three islands, so the line reads "sentence · CODE". Giving the
/// whole line the direction of the text keeps "CODE · sentence" in English and "sentence · CODE" (mirrored) in Arabic.
/// </summary>
public static class Bidi
{
    /// <summary>"rtl" when the first strong character is Arabic or Hebrew, "ltr" when it is Latin, "auto" when the text has none.</summary>
    public static string Dir(string? text)
    {
        if (text is null) return "auto";
        foreach (var c in text)
        {
            if (IsRtl(c)) return "rtl";
            if (char.IsLetter(c)) return "ltr";
        }
        return "auto";
    }

    private static bool IsRtl(char c) =>
        c is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFF');
}
