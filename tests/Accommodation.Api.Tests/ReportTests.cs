using System.Net;
using Accommodation.Api.Reports;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class ReportTests(ApiFactory factory)
{
    public static TheoryData<string, string> ReportsAndFormats()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in new[] { "occupancy", "maintenance", "preventive-maintenance", "inventory-discrepancies", "workers" })
            foreach (var format in new[] { "pdf", "xlsx", "csv" })
                data.Add(name, format);
        return data;
    }

    [Fact]
    public async Task Catalog_lists_the_reports_with_their_parameters()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var defs = await faisal.GetAsync<List<ReportDefinitionDto>>("api/reports");
        Assert.Equal(["inventory-discrepancies", "maintenance", "occupancy", "preventive-maintenance", "workers"], defs.Select(d => d.Name).ToArray());
        Assert.All(defs, d => Assert.Equal(["pdf", "xlsx", "csv"], d.Formats));
        Assert.Contains("Workers.View", defs.Single(d => d.Name == "workers").RequiredPermissions);
        Assert.Contains(defs.Single(d => d.Name == "maintenance").Parameters, p => p.Name == "status");
        Assert.Contains(defs.Single(d => d.Name == "preventive-maintenance").Parameters, p => p is { Name: "status", Type: "PreventiveOccurrenceStatus" });
    }

    [Fact]
    public async Task Preventive_report_lists_plans_and_filters_visits()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        using var all = await faisal.GetAsync("api/reports/preventive-maintenance?format=csv");
        var csv = await all.Content.ReadAsStringAsync();
        Assert.Contains("\nPlans\n", csv.Replace("\r", ""));
        Assert.Contains("\nVisits\n", csv.Replace("\r", ""));
        Assert.Contains("Split AC filter cleaning,B1,", csv);                       // seeded plan row
        Assert.Contains("Active plans,", csv);

        using var completed = await faisal.GetAsync("api/reports/preventive-maintenance?status=Completed&format=csv");
        var visitRows = (await completed.Content.ReadAsStringAsync()).Replace("\r", "").Split("\nVisits\n")[1].Split('\n').Skip(1).Where(l => l.Length > 0).ToList();
        Assert.NotEmpty(visitRows);
        Assert.All(visitRows, r => Assert.Contains(",Completed,", r));

        var sami = await factory.AsAsync(TestUsers.Sami);              // B1 only
        using var b2 = await sami.GetAsync("api/reports/preventive-maintenance?buildingCode=B2&format=csv");
        Assert.Equal(HttpStatusCode.Forbidden, b2.StatusCode);
        using var scoped = await sami.GetAsync("api/reports/preventive-maintenance?format=csv");
        var scopedCsv = await scoped.Content.ReadAsStringAsync();
        Assert.Contains(",B1,", scopedCsv);
        Assert.DoesNotContain(",B2,", scopedCsv);

        using var badStatus = await faisal.GetAsync("api/reports/preventive-maintenance?status=Nope");
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ReportsAndFormats))]
    public async Task Every_report_renders_in_every_format(string name, string format)
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        using var resp = await faisal.GetAsync($"api/reports/{name}?format={format}");
        Assert.True(resp.IsSuccessStatusCode, $"{name}/{format} -> {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");

        var bytes = await resp.Content.ReadAsByteArrayAsync();
        var mediaType = resp.Content.Headers.ContentType?.MediaType;
        Assert.Contains($"{name}-", resp.Content.Headers.ContentDisposition?.FileNameStar ?? resp.Content.Headers.ContentDisposition?.FileName ?? "");
        switch (format)
        {
            case "pdf":
                Assert.Equal("application/pdf", mediaType);
                Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
                break;
            case "xlsx":
                Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", mediaType);
                Assert.Equal("PK", System.Text.Encoding.ASCII.GetString(bytes, 0, 2));
                break;
            case "csv":
                Assert.Equal("text/csv", mediaType);
                Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);               // UTF-8 BOM for Excel
                Assert.Contains("Generated,", System.Text.Encoding.UTF8.GetString(bytes));
                break;
        }
    }

    [Fact]
    public async Task Filters_scope_and_masking_apply_to_report_data()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        using var completed = await faisal.GetAsync("api/reports/maintenance?status=Completed&format=csv");
        var csv = await completed.Content.ReadAsStringAsync();
        var rows = csv.Split('\n').Where(l => l.StartsWith("MR-")).ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Contains(",Completed,", r));

        var noor = await factory.AsAsync(TestUsers.Noor);             // Workers.View, no ViewSensitive
        using var masked = await noor.GetAsync("api/reports/workers?format=csv");
        var workerLines = (await masked.Content.ReadAsStringAsync()).Split('\n').Where(l => l.StartsWith("W1")).ToList();
        Assert.NotEmpty(workerLines);
        Assert.All(workerLines, l => Assert.Contains(",******", l));

        using var clear = await faisal.GetAsync("api/reports/workers?format=csv");
        Assert.DoesNotContain("******", await clear.Content.ReadAsStringAsync());

        var sami = await factory.AsAsync(TestUsers.Sami);              // B1 only
        using var b2 = await sami.GetAsync("api/reports/occupancy?buildingCode=B2&format=csv");
        Assert.Equal(HttpStatusCode.Forbidden, b2.StatusCode);
        using var b1 = await sami.GetAsync("api/reports/occupancy?format=csv");
        var scoped = await b1.Content.ReadAsStringAsync();
        Assert.Contains("\nB1,", scoped);
        Assert.DoesNotContain("\nB2,", scoped);
    }

    [Fact]
    public async Task Errors_are_problem_details()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        using var unknown = await faisal.GetAsync("api/reports/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("Unknown report", (await unknown.ReadProblemAsync()).Title);

        using var badFormat = await faisal.GetAsync("api/reports/occupancy?format=docx");
        Assert.Equal(HttpStatusCode.BadRequest, badFormat.StatusCode);
        Assert.Contains("format", (await badFormat.ReadProblemAsync()).Errors.Keys);

        using var badStatus = await faisal.GetAsync("api/reports/maintenance?status=Broken");
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
        Assert.Contains("status", (await badStatus.ReadProblemAsync()).Errors.Keys);

        var sami = await factory.AsAsync(TestUsers.Sami);              // no Workers.View
        using var forbidden = await sami.GetAsync("api/reports/workers");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("Missing permission", (await forbidden.ReadProblemAsync()).Title);
    }
}
