using Accommodation.Api.Reports;
using Accommodation.Api.Reports.Renderers;

namespace Accommodation.Api.Tests;

/// <summary>
/// The PDF Arabic layer: letters take their contextual presentation forms, lam-alef becomes a ligature, and the
/// string is reordered so a left-to-right glyph renderer shows Arabic right to left with Latin words and numbers
/// kept in reading order. Pure unit tests; no API host needed.
/// </summary>
public sealed class ArabicShaperTests
{
    [Fact]
    public void Latin_text_is_untouched()
    {
        Assert.Equal("B1 / 105 / A", ArabicShaper.Shape("B1 / 105 / A"));
        Assert.Equal("", ArabicShaper.Shape(""));
        Assert.Equal("", ArabicShaper.Shape(null));
        Assert.False(ArabicShaper.ContainsArabic("Ahmed 2026"));
        Assert.True(ArabicShaper.ContainsArabic("أحمد"));
    }

    [Fact]
    public void Letters_take_initial_medial_and_final_forms()
    {
        // محمد: meem initial, hah medial, meem medial, dal final (logical order), then reversed for drawing.
        Assert.Equal("ﻣﺤﻤﺪ", ArabicShaper.Join("محمد"));
        Assert.Equal("ﺪﻤﺤﻣ", ArabicShaper.Shape("محمد"));
    }

    [Fact]
    public void Lam_alef_is_one_ligature_and_non_joining_letters_break_the_chain()
    {
        Assert.Equal("ﻻ", ArabicShaper.Join("لا"));                                   // isolated ligature
        // السلام: alef isolated, lam initial, seen medial, lam-alef final ligature, meem isolated (nothing joins after an alef).
        Assert.Equal("ﺍﻟﺴﻼﻡ", ArabicShaper.Join("السلام"));
        // عليكم: ain initial, lam medial, yeh medial, kaf medial, meem final.
        Assert.Equal("ﻋﻠﻴﻜﻢ", ArabicShaper.Join("عليكم"));
    }

    [Fact]
    public void Diacritics_stay_on_their_letter_and_do_not_affect_joining()
    {
        // بَد: beh initial (fatha in between), dal final.
        Assert.Equal("ﺑَﺪ", ArabicShaper.Join("بَد"));
        Assert.Equal("ﺪﺑَ", ArabicShaper.Shape("بَد"));                      // mark follows its base after reversal
    }

    [Fact]
    public void Mixed_text_keeps_latin_and_numbers_in_reading_order()
    {
        // Latin base: the Arabic word is the only part reversed.
        Assert.Equal("B1 / 105 / ﻰﻨﺒﻣ", ArabicShaper.Shape("B1 / 105 / مبنى"));
        // Arabic base: visually "105" sits left of the (reversed) Arabic word, so it reads 105 from the right side.
        // رقم: reh isolated (it never joins forward), qaf initial, meem final.
        Assert.Equal("105 ﻢﻗﺭ", ArabicShaper.Shape("رقم 105"));
        // Brackets inside an Arabic run are mirrored when reversed, so they still enclose the word on the page.
        Assert.Equal("(ﺪﻤﺤﻣ)", ArabicShaper.Shape("(محمد)"));
    }

    [Fact]
    public void Pdf_renderer_accepts_arabic_text()
    {
        var doc = new ReportDocument
        {
            Title = "تقرير العمال", Subtitle = "مبنى B1 · 2026-12-08", FileStem = "arabic-smoke", GeneratedAt = DateTimeOffset.UtcNow, GeneratedBy = "اختبار"
        };
        doc.Facts.Add(new("العمال", "3"));
        var section = new ReportSection { Title = "العمال المسكّنون", Columns = [new("الرقم الوظيفي"), new("الاسم", Width: 2), new("السرير")] };
        section.Rows.Add(["W10001", "محمد عبد الله", "B1 / 105 / A"]);
        section.Rows.Add(["W10002", "Rahim Uddin", "B2 / 201 / C"]);
        doc.Sections.Add(section);

        var bytes = new PdfRenderer().Render(doc);
        Assert.True(bytes.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }
}
