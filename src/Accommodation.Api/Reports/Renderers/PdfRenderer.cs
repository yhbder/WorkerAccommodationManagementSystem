using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace Accommodation.Api.Reports.Renderers;

/// <summary>
/// A4 PDF through PDFsharp/MigraDoc (MIT). Title block, facts strip, then one table per section with a
/// repeating header row and page numbers in the footer. Wide reports switch to landscape.
/// Text is Latin only for now: MigraDoc does not shape Arabic; an Arabic PDF needs a shaping layer later.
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
        // The PDFsharp Core build resolves no fonts on its own. On Windows the installed TrueType fonts are enough;
        // on Linux/macOS ship TTFs and register an IFontResolver here before deploying there.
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
        footer.AddText($"{doc.Title} · generated {doc.GeneratedAt:yyyy-MM-dd HH:mm} UTC by {doc.GeneratedBy} · page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();

        var title = section.AddParagraph(doc.Title);
        title.Format.Font.Size = 16;
        title.Format.Font.Bold = true;
        title.Format.SpaceAfter = Unit.FromPoint(2);
        if (doc.Subtitle is not null)
        {
            var sub = section.AddParagraph(doc.Subtitle);
            sub.Format.Font.Size = 10;
            sub.Format.Font.Color = Muted;
        }

        if (doc.Facts.Count > 0)
        {
            var facts = section.AddParagraph();
            facts.Format.SpaceBefore = Unit.FromPoint(8);
            facts.Format.SpaceAfter = Unit.FromPoint(4);
            for (var i = 0; i < doc.Facts.Count; i++)
            {
                if (i > 0) facts.AddFormattedText("    ", TextFormat.NotBold);
                facts.AddFormattedText(doc.Facts[i].Key + ": ", TextFormat.NotBold).Color = Muted;
                facts.AddFormattedText(doc.Facts[i].Value, TextFormat.Bold);
            }
        }

        var pageWidth = section.PageSetup.Orientation == Orientation.Landscape ? 29.7 : 21.0;
        var usable = Unit.FromCentimeter(pageWidth - 3.0);

        foreach (var s in doc.Sections)
        {
            var heading = section.AddParagraph(s.Title);
            heading.Format.Font.Size = 11;
            heading.Format.Font.Bold = true;
            heading.Format.SpaceBefore = Unit.FromPoint(12);
            heading.Format.SpaceAfter = Unit.FromPoint(4);
            heading.Format.KeepWithNext = true;

            if (s.Rows.Count == 0)
            {
                var none = section.AddParagraph("No rows.");
                none.Format.Font.Color = Muted;
                continue;
            }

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
            for (var i = 0; i < s.Columns.Count; i++) header.Cells[i].AddParagraph(s.Columns[i].Header);

            foreach (var data in s.Rows) AddRow(table, data, s, bold: false);
            if (s.Footer is not null)
            {
                var row = AddRow(table, s.Footer, s, bold: true);
                row.Shading.Color = HeaderFill;
            }
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var ms = new MemoryStream();
        renderer.PdfDocument.Save(ms, false);
        return ms.ToArray();
    }

    private static Row AddRow(Table table, object?[] data, ReportSection s, bool bold)
    {
        var row = table.AddRow();
        row.Format.Font.Bold = bold;
        for (var i = 0; i < s.Columns.Count; i++)
            row.Cells[i].AddParagraph(ReportFormatting.Text(i < data.Length ? data[i] : null, s.Columns[i]));
        return row;
    }
}
