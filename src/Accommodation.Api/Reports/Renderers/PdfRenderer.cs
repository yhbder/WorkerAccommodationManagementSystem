using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace Accommodation.Api.Reports.Renderers;

/// <summary>
/// A4 PDF through PDFsharp/MigraDoc (MIT). Title block, facts strip, then one table per section with a
/// repeating header row and page numbers in the footer. Wide reports switch to landscape.
/// MigraDoc draws glyphs left to right in string order and does no Arabic joining, so every text goes through
/// <see cref="ArabicShaper"/>: Arabic is shaped into presentation forms and reordered visually, and cells that hold
/// Arabic are right-aligned. Latin text passes through untouched.
/// </summary>
public sealed class PdfRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Pdf;
    public string ContentType => "application/pdf";
    public string Extension => ".pdf";

    private static readonly Color HeaderFill = Color.FromRgb(0xE9, 0xEC, 0xEF);
    private static readonly Color Border = Color.FromRgb(0xC8, 0xCC, 0xD0);
    private static readonly Color Muted = Color.FromRgb(0x6C, 0x75, 0x7D);

    static PdfRenderer()
    {
        // The PDFsharp Core build resolves no fonts on its own. On Windows the installed TrueType fonts are enough
        // (Arial carries the Arabic presentation forms); on Linux/macOS ship TTFs and register an IFontResolver here.
        if (OperatingSystem.IsWindows()) PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    }

    public byte[] Render(ReportDocument doc)
    {
        var document = new Document();
        document.Info.Title = doc.Title;
        document.Info.Author = "CPC Workers' Accommodation";
        document.Styles[StyleNames.Normal]!.Font.Name = "Arial";
        document.Styles[StyleNames.Normal]!.Font.Size = 8.5;

        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.Orientation = doc.Landscape ? Orientation.Landscape : Orientation.Portrait;
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.TopMargin = Unit.FromCentimeter(1.6);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(1.6);

        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Font.Size = 7.5;
        footer.Format.Font.Color = Muted;
        footer.AddText(T($"{doc.Title} · generated {doc.GeneratedAt:yyyy-MM-dd HH:mm} UTC by {doc.GeneratedBy} · page "));
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();

        var title = section.AddParagraph(T(doc.Title));
        title.Format.Font.Size = 16;
        title.Format.Font.Bold = true;
        title.Format.SpaceAfter = Unit.FromPoint(2);
        AlignForText(title, doc.Title);
        if (doc.Subtitle is not null)
        {
            var sub = section.AddParagraph(T(doc.Subtitle));
            sub.Format.Font.Size = 10;
            sub.Format.Font.Color = Muted;
            AlignForText(sub, doc.Subtitle);
        }

        if (doc.Facts.Count > 0)
        {
            var facts = section.AddParagraph();
            facts.Format.SpaceBefore = Unit.FromPoint(8);
            facts.Format.SpaceAfter = Unit.FromPoint(4);
            for (var i = 0; i < doc.Facts.Count; i++)
            {
                if (i > 0) facts.AddFormattedText("    ", TextFormat.NotBold);
                facts.AddFormattedText(T(doc.Facts[i].Key) + ": ", TextFormat.NotBold).Color = Muted;
                facts.AddFormattedText(T(doc.Facts[i].Value), TextFormat.Bold);
            }
        }

        var pageWidth = section.PageSetup.Orientation == Orientation.Landscape ? 29.7 : 21.0;
        var usable = Unit.FromCentimeter(pageWidth - 3.0);

        foreach (var s in doc.Sections)
        {
            var heading = section.AddParagraph(T(s.Title));
            heading.Format.Font.Size = 11;
            heading.Format.Font.Bold = true;
            heading.Format.SpaceBefore = Unit.FromPoint(12);
            heading.Format.SpaceAfter = Unit.FromPoint(4);
            heading.Format.KeepWithNext = true;
            AlignForText(heading, s.Title);

            if (s.Rows.Count == 0)
            {
                var none = section.AddParagraph("No rows.");
                none.Format.Font.Color = Muted;
                continue;
            }

            // MigraDoc lays a table out again from its first row for every page it spans, so one table of
            // thousands of rows costs quadratic time (a 5,000-row roster took over 30 s). Long sections are
            // therefore cut into consecutive tables of a few pages each; the tables flow one after the other
            // with no gap, so a reader sees one long table with its header row repeated at every page top
            // (HeadingFormat) and again every few pages where a chunk starts. Short sections, the common case,
            // stay a single table.
            for (var offset = 0; offset < s.Rows.Count; offset += RowsPerTable)
            {
                var table = NewTable(section, s, usable);
                var last = Math.Min(offset + RowsPerTable, s.Rows.Count);
                for (var i = offset; i < last; i++) AddRow(table, s.Rows[i], s, bold: false);
                if (last == s.Rows.Count && s.Footer is not null)
                {
                    var row = AddRow(table, s.Footer, s, bold: true);
                    row.Shading.Color = HeaderFill;
                }
                // Never a header row alone at the foot of a page: keep it with up to two following rows. MigraDoc
                // indexes past the table's end (ArgumentOutOfRangeException) when KeepWith reaches beyond the last
                // row, which a one-row section or a last chunk of one row does.
                table.Rows[0].KeepWith = Math.Min(2, table.Rows.Count - 1);
            }
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var ms = new MemoryStream();
        renderer.PdfDocument.Save(ms, false);
        return ms.ToArray();
    }

    /// <summary>Rows per table chunk: about three A4 pages at 8 pt, small enough that the re-layout per page stays cheap.</summary>
    private const int RowsPerTable = 120;

    private static Table NewTable(Section section, ReportSection s, Unit usable)
    {
        var table = section.AddTable();
        table.Borders.Color = Border;
        table.Borders.Width = 0.4;
        table.Format.Font.Size = 8;
        table.LeftPadding = Unit.FromPoint(3);
        table.RightPadding = Unit.FromPoint(3);
        table.TopPadding = Unit.FromPoint(2);
        table.BottomPadding = Unit.FromPoint(2);

        var totalWeight = s.Columns.Sum(c => c.Width);
        foreach (var c in s.Columns)
        {
            var col = table.AddColumn(Unit.FromPoint(usable.Point * c.Width / totalWeight));
            col.Format.Alignment = c.Align switch
            {
                ReportAlign.Right => ParagraphAlignment.Right,
                ReportAlign.Center => ParagraphAlignment.Center,
                _ => ParagraphAlignment.Left
            };
        }

        var header = table.AddRow();
        header.HeadingFormat = true;
        header.Shading.Color = HeaderFill;
        header.Format.Font.Bold = true;
        for (var i = 0; i < s.Columns.Count; i++) AddCell(header.Cells[i], s.Columns[i].Header, s.Columns[i]);
        return table;
    }

    private static Row AddRow(Table table, object?[] data, ReportSection s, bool bold)
    {
        var row = table.AddRow();
        row.Format.Font.Bold = bold;
        for (var i = 0; i < s.Columns.Count; i++)
            AddCell(row.Cells[i], ReportFormatting.Text(i < data.Length ? data[i] : null, s.Columns[i]), s.Columns[i]);
        return row;
    }

    /// <summary>Writes the cell text shaped; a left-aligned column shows Arabic text right-aligned, as a reader expects.</summary>
    private static void AddCell(Cell cell, string text, ReportColumn column)
    {
        var p = cell.AddParagraph(T(text));
        if (column.Align == ReportAlign.Left && ArabicShaper.ContainsArabic(text)) p.Format.Alignment = ParagraphAlignment.Right;
    }

    private static void AlignForText(Paragraph p, string text)
    {
        if (ArabicShaper.ContainsArabic(text)) p.Format.Alignment = ParagraphAlignment.Right;
    }

    private static string T(string? text) => ArabicShaper.Shape(text);
}
