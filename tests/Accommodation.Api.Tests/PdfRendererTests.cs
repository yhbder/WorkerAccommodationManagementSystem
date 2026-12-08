using System.Diagnostics;
using Accommodation.Api.Reports;
using Accommodation.Api.Reports.Renderers;
using PdfSharp.Pdf.IO;

namespace Accommodation.Api.Tests;

/// <summary>
/// The PDF renderer at report size. MigraDoc lays a table out again for every page it spans, so a single
/// table of thousands of rows is quadratic; the renderer cuts long sections into chunks. These tests pin the
/// behaviour that matters to a user: a long report comes out complete and in seconds, not minutes, and a
/// short one is still a single flowing table. Pure unit tests; no API host needed.
/// </summary>
public sealed class PdfRendererTests
{
    private static ReportDocument Roster(int rows)
    {
        var doc = new ReportDocument { Title = "Worker roster", FileStem = "workers", GeneratedAt = DateTimeOffset.UtcNow, GeneratedBy = "tests" };
        doc.Facts.Add(new("Workers", rows.ToString()));
        var section = new ReportSection
        {
            Title = "Workers",
            Columns =
            [
                new("Employee no.", Width: 1), new("Name", Width: 1.8), new("Nationality", Width: 1), new("National ID", Width: 1.1),
                new("Employer", Width: 1.6), new("Building", Width: 0.8), new("Room", Width: 0.6), new("Bed", Width: 0.5),
                new("Checked in", Width: 1, Format: "yyyy-MM-dd"), new("Expected check-out", Width: 1.2, Format: "yyyy-MM-dd")
            ]
        };
        for (var i = 1; i <= rows; i++)
            section.Rows.Add([$"W{i:00000}", $"Worker {i}", "Indian", $"2{i:000000000}", $"Contractor {i % 40 + 1} Co.", $"V{i % 25 + 1:00}", $"{i % 4 + 1}{i % 15 + 1:00}", "A",
                DateTimeOffset.UtcNow.AddDays(-i), (DateOnly?)null]);
        doc.Sections.Add(section);
        return doc;
    }

    private static int PageCount(byte[] pdf)
    {
        using var stream = new MemoryStream(pdf);
        using var document = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        return document.PageCount;
    }

    [Fact]
    public void A_five_thousand_row_report_renders_in_seconds_and_spans_the_expected_pages()
    {
        var watch = Stopwatch.StartNew();
        var pdf = new PdfRenderer().Render(Roster(5000));
        watch.Stop();

        // Landscape A4 at 8 pt holds about 34 rows: 5,000 rows is roughly 150 pages. Before chunking this took
        // over 30 s; the bound below is loose enough for a slow build agent and tight enough to catch a regression
        // to quadratic layout.
        Assert.InRange(PageCount(pdf), 120, 200);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"5,000 rows took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public void A_short_report_is_one_page_with_its_rows()
    {
        var pdf = new PdfRenderer().Render(Roster(20));
        Assert.Equal(1, PageCount(pdf));
        Assert.True(pdf.Length > 1000);
    }

    /// <summary>
    /// Chunk edges: a one-row table (the header keeps with two rows that are not there), a last chunk of one row,
    /// and a footer that lands alone in the last chunk. Each must render, not throw.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(120, false)]
    [InlineData(120, true)]
    [InlineData(121, false)]
    [InlineData(121, true)]
    [InlineData(241, true)]
    public void Tables_render_at_every_chunk_boundary(int rows, bool footer)
    {
        var doc = Roster(rows);
        if (footer) doc.Sections[0].Footer = ["Total", rows, null, null, null, null, null, null, null, null];
        var pdf = new PdfRenderer().Render(doc);
        Assert.InRange(PageCount(pdf), 1, rows / 20 + 2);
    }
}
