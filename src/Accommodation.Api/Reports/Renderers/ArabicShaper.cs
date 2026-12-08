using System.Text;

namespace Accommodation.Api.Reports.Renderers;

/// <summary>
/// Makes Arabic readable in a renderer that draws glyphs left to right in string order and knows nothing about
/// joining (PDFsharp/MigraDoc). Two steps: letters are replaced by their contextual presentation forms
/// (Unicode FE70–FEFF, with the lam-alef ligatures), then the string is reordered visually: right-to-left runs are
/// reversed while Latin words and numbers inside them keep their reading order. Strings without Arabic are returned
/// unchanged, so the cost is one scan per cell.
/// </summary>
public static class ArabicShaper
{
    // isolated, final, initial, medial. Letters with only two forms repeat isolated/final (they never join forward).
    private static readonly Dictionary<char, (char Iso, char Fin, char Ini, char Med)> Forms = new()
    {
        ['ء'] = ('ﺀ', 'ﺀ', 'ﺀ', 'ﺀ'), // hamza
        ['آ'] = ('ﺁ', 'ﺂ', 'ﺁ', 'ﺂ'), // alef madda
        ['أ'] = ('ﺃ', 'ﺄ', 'ﺃ', 'ﺄ'), // alef hamza above
        ['ؤ'] = ('ﺅ', 'ﺆ', 'ﺅ', 'ﺆ'), // waw hamza
        ['إ'] = ('ﺇ', 'ﺈ', 'ﺇ', 'ﺈ'), // alef hamza below
        ['ئ'] = ('ﺉ', 'ﺊ', 'ﺋ', 'ﺌ'), // yeh hamza
        ['ا'] = ('ﺍ', 'ﺎ', 'ﺍ', 'ﺎ'), // alef
        ['ب'] = ('ﺏ', 'ﺐ', 'ﺑ', 'ﺒ'), // beh
        ['ة'] = ('ﺓ', 'ﺔ', 'ﺓ', 'ﺔ'), // teh marbuta
        ['ت'] = ('ﺕ', 'ﺖ', 'ﺗ', 'ﺘ'), // teh
        ['ث'] = ('ﺙ', 'ﺚ', 'ﺛ', 'ﺜ'), // theh
        ['ج'] = ('ﺝ', 'ﺞ', 'ﺟ', 'ﺠ'), // jeem
        ['ح'] = ('ﺡ', 'ﺢ', 'ﺣ', 'ﺤ'), // hah
        ['خ'] = ('ﺥ', 'ﺦ', 'ﺧ', 'ﺨ'), // khah
        ['د'] = ('ﺩ', 'ﺪ', 'ﺩ', 'ﺪ'), // dal
        ['ذ'] = ('ﺫ', 'ﺬ', 'ﺫ', 'ﺬ'), // thal
        ['ر'] = ('ﺭ', 'ﺮ', 'ﺭ', 'ﺮ'), // reh
        ['ز'] = ('ﺯ', 'ﺰ', 'ﺯ', 'ﺰ'), // zain
        ['س'] = ('ﺱ', 'ﺲ', 'ﺳ', 'ﺴ'), // seen
        ['ش'] = ('ﺵ', 'ﺶ', 'ﺷ', 'ﺸ'), // sheen
        ['ص'] = ('ﺹ', 'ﺺ', 'ﺻ', 'ﺼ'), // sad
        ['ض'] = ('ﺽ', 'ﺾ', 'ﺿ', 'ﻀ'), // dad
        ['ط'] = ('ﻁ', 'ﻂ', 'ﻃ', 'ﻄ'), // tah
        ['ظ'] = ('ﻅ', 'ﻆ', 'ﻇ', 'ﻈ'), // zah
        ['ع'] = ('ﻉ', 'ﻊ', 'ﻋ', 'ﻌ'), // ain
        ['غ'] = ('ﻍ', 'ﻎ', 'ﻏ', 'ﻐ'), // ghain
        ['ف'] = ('ﻑ', 'ﻒ', 'ﻓ', 'ﻔ'), // feh
        ['ق'] = ('ﻕ', 'ﻖ', 'ﻗ', 'ﻘ'), // qaf
        ['ك'] = ('ﻙ', 'ﻚ', 'ﻛ', 'ﻜ'), // kaf
        ['ل'] = ('ﻝ', 'ﻞ', 'ﻟ', 'ﻠ'), // lam
        ['م'] = ('ﻡ', 'ﻢ', 'ﻣ', 'ﻤ'), // meem
        ['ن'] = ('ﻥ', 'ﻦ', 'ﻧ', 'ﻨ'), // noon
        ['ه'] = ('ﻩ', 'ﻪ', 'ﻫ', 'ﻬ'), // heh
        ['و'] = ('ﻭ', 'ﻮ', 'ﻭ', 'ﻮ'), // waw
        ['ى'] = ('ﻯ', 'ﻰ', 'ﯨ', 'ﯩ'), // alef maksura (joins in Persian/Uyghur usage; Arabic keeps it final)
        ['ي'] = ('ﻱ', 'ﻲ', 'ﻳ', 'ﻴ'), // yeh
        ['ٱ'] = ('ﭐ', 'ﭑ', 'ﭐ', 'ﭑ'), // alef wasla
        ['پ'] = ('ﭖ', 'ﭗ', 'ﭘ', 'ﭙ'), // peh
        ['چ'] = ('ﭺ', 'ﭻ', 'ﭼ', 'ﭽ'), // tcheh
        ['ژ'] = ('ﮊ', 'ﮋ', 'ﮊ', 'ﮋ'), // jeh
        ['ک'] = ('ﮎ', 'ﮏ', 'ﮐ', 'ﮑ'), // keheh
        ['گ'] = ('ﮒ', 'ﮓ', 'ﮔ', 'ﮕ'), // gaf
        ['ی'] = ('ﯼ', 'ﯽ', 'ﯾ', 'ﯿ'), // farsi yeh
    };

    /// <summary>Letters that connect to the following letter (dual-joining). Everything else in <see cref="Forms"/> joins only backwards, except hamza which never joins.</summary>
    private static readonly HashSet<char> DualJoining =
    [
        'ئ', 'ب', 'ت', 'ث', 'ج', 'ح', 'خ', 'س', 'ش', 'ص', 'ض', 'ط', 'ظ',
        'ع', 'غ', 'ف', 'ق', 'ك', 'ل', 'م', 'ن', 'ه', 'ي', 'پ', 'چ', 'ک', 'گ', 'ی', Tatweel
    ];

    private const char Tatweel = 'ـ';
    private const char Lam = 'ل';

    // lam + alef variants: (isolated, final)
    private static readonly Dictionary<char, (char Iso, char Fin)> LamAlef = new()
    {
        ['آ'] = ('ﻵ', 'ﻶ'),
        ['أ'] = ('ﻷ', 'ﻸ'),
        ['إ'] = ('ﻹ', 'ﻺ'),
        ['ا'] = ('ﻻ', 'ﻼ'),
    };

    public static bool ContainsArabic(string? s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (var c in s) if (IsArabic(c)) return true;
        return false;
    }

    /// <summary>Shaped and visually ordered text, ready to be drawn left to right. Non-Arabic strings come back as they are.</summary>
    public static string Shape(string? s)
    {
        if (string.IsNullOrEmpty(s) || !ContainsArabic(s)) return s ?? "";
        return Reorder(Join(s));
    }

    // ---- step 1: contextual forms ---------------------------------------------------------------

    /// <summary>Replaces Arabic letters by their presentation forms in logical order (no reordering yet).</summary>
    public static string Join(string s)
    {
        var chars = s.ToCharArray();
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (IsTransparent(c)) { sb.Append(c); continue; }
            if (c == Tatweel) { sb.Append(c); continue; }
            if (!Forms.TryGetValue(c, out var f)) { sb.Append(c); continue; }

            var prevJoins = PreviousJoins(chars, i);
            // lam + alef becomes one ligature glyph; the alef never joins forward, so the pair is isolated or final.
            if (c == Lam && NextLetter(chars, i) is { } ni && LamAlef.TryGetValue(chars[ni], out var lig))
            {
                sb.Append(prevJoins ? lig.Fin : lig.Iso);
                for (var k = i + 1; k < ni; k++) sb.Append(chars[k]);   // diacritics between lam and alef
                i = ni;
                continue;
            }
            var canJoinNext = DualJoining.Contains(c);
            var nextJoins = canJoinNext && NextLetter(chars, i) is { } nj && JoinsBackwards(chars[nj]);
            sb.Append((prevJoins, nextJoins) switch
            {
                (true, true) => f.Med,
                (true, false) => f.Fin,
                (false, true) => f.Ini,
                _ => f.Iso
            });
        }
        return sb.ToString();
    }

    private static bool PreviousJoins(char[] chars, int i)
    {
        for (var k = i - 1; k >= 0; k--)
        {
            if (IsTransparent(chars[k])) continue;
            return DualJoining.Contains(chars[k]) && (Forms.ContainsKey(chars[k]) || chars[k] == Tatweel);
        }
        return false;
    }

    private static int? NextLetter(char[] chars, int i)
    {
        for (var k = i + 1; k < chars.Length; k++)
        {
            if (IsTransparent(chars[k])) continue;
            return k;
        }
        return null;
    }

    /// <summary>Whether the letter accepts a connection from the previous letter (every Arabic letter except hamza; tatweel too).</summary>
    private static bool JoinsBackwards(char c) => c == Tatweel || (Forms.ContainsKey(c) && c != 'ء');

    /// <summary>Harakat and other marks that sit on a letter and do not affect joining.</summary>
    private static bool IsTransparent(char c) => c is >= 'ً' and <= 'ٟ' or 'ٰ' or >= 'ۖ' and <= 'ۭ' or 'ؐ' or 'ؑ' or 'ؒ' or 'ؓ' or 'ؔ' or 'ؕ';

    // ---- step 2: visual ordering ----------------------------------------------------------------

    private enum Dir { L, R, N, EN }

    /// <summary>
    /// A small bidi: strong Arabic = R, letters = L, digits = EN, the rest neutral. Neutrals between two runs of the
    /// same direction take it, otherwise the base direction. With a right-to-left base the run order is reversed and
    /// every R run is reversed character by character (brackets mirrored); L and number runs keep their order so
    /// "B1 / 105" inside an Arabic sentence still reads B1 / 105.
    /// </summary>
    public static string Reorder(string s)
    {
        if (s.Length == 0) return s;
        var dirs = new Dir[s.Length];
        for (var i = 0; i < s.Length; i++) dirs[i] = Classify(s[i]);

        var baseDir = Dir.L;
        foreach (var d in dirs) { if (d == Dir.R) { baseDir = Dir.R; break; } if (d == Dir.L) break; }

        // Numbers next to Arabic behave like a left-to-right island; numbers inside Latin text are Latin.
        for (var i = 0; i < dirs.Length; i++) if (dirs[i] == Dir.EN) dirs[i] = Dir.L;

        // Resolve neutrals.
        var i0 = 0;
        while (i0 < dirs.Length)
        {
            if (dirs[i0] != Dir.N) { i0++; continue; }
            var i1 = i0;
            while (i1 < dirs.Length && dirs[i1] == Dir.N) i1++;
            var before = i0 > 0 ? dirs[i0 - 1] : baseDir;
            var after = i1 < dirs.Length ? dirs[i1] : baseDir;
            var resolved = before == after ? before : baseDir;
            for (var k = i0; k < i1; k++) dirs[k] = resolved;
            i0 = i1;
        }

        // Split into runs.
        var runs = new List<(Dir Dir, string Text)>();
        var start = 0;
        for (var i = 1; i <= s.Length; i++)
        {
            if (i == s.Length || dirs[i] != dirs[start])
            {
                runs.Add((dirs[start], s[start..i]));
                start = i;
            }
        }

        var sb = new StringBuilder(s.Length);
        if (baseDir == Dir.R)
        {
            for (var r = runs.Count - 1; r >= 0; r--) sb.Append(runs[r].Dir == Dir.R ? ReverseRtl(runs[r].Text) : runs[r].Text);
        }
        else
        {
            foreach (var run in runs) sb.Append(run.Dir == Dir.R ? ReverseRtl(run.Text) : run.Text);
        }
        return sb.ToString();
    }

    /// <summary>Reverses a right-to-left run, keeping each combining mark after its base letter and mirroring brackets.</summary>
    private static string ReverseRtl(string run)
    {
        var sb = new StringBuilder(run.Length);
        var i = run.Length - 1;
        while (i >= 0)
        {
            var end = i;
            while (i > 0 && IsTransparent(run[i])) i--;
            var baseIndex = i;
            sb.Append(Mirror(run[baseIndex]));
            for (var k = baseIndex + 1; k <= end; k++) sb.Append(run[k]);
            i = baseIndex - 1;
        }
        return sb.ToString();
    }

    private static char Mirror(char c) => c switch
    {
        '(' => ')', ')' => '(', '[' => ']', ']' => '[', '{' => '}', '}' => '{', '<' => '>', '>' => '<', '«' => '»', '»' => '«', _ => c
    };

    private static Dir Classify(char c)
    {
        if (IsArabic(c) || IsTransparent(c)) return Dir.R;
        if (char.IsDigit(c)) return Dir.EN;
        if (char.IsLetter(c)) return Dir.L;
        return Dir.N;
    }

    private static bool IsArabic(char c) =>
        c is >= '؀' and <= 'ۿ' or >= 'ݐ' and <= 'ݿ' or >= 'ࢠ' and <= 'ࣿ' or >= 'ﭐ' and <= '﷿' or >= 'ﹰ' and <= '﻿';
}
