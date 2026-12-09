using System.Net;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inquiries;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Workers;

namespace Accommodation.Api.Tests;

/// <summary>
/// The worker inquiry forms: the expiry-date operators (boundaries and the null handling of !=), the validation of
/// the filter, building scope and permissions, masking, the movement history's start / end pairing, and the exports in
/// every format and both languages. The class seeds its own employer with workers whose expiry dates are known, so the
/// expected rows do not depend on the random demo data.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class InquiryTests(ApiFactory factory)
{
    private const string EmployerCode = "INQ";
    private static readonly DateOnly Pivot = new(2027, 1, 15);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Guid? _employerId;

    /// <summary>Five workers of one employer: expiries 10, 15, 20 January 2027, none, and a second 15 January.</summary>
    private static readonly DateOnly ContractEnd = new(2027, 12, 31);

    private async Task<Guid> EmployerAsync(HttpClient faisal)
    {
        await Gate.WaitAsync();
        try
        {
            if (_employerId is { } cached) return cached;
            var employers = await faisal.GetAsync<List<EmployerDto>>("api/employers");
            var employer = employers.FirstOrDefault(e => e.Code == EmployerCode);
            if (employer is null)
            {
                using var created = await faisal.PostAsync("api/employers", new SaveEmployerRequest(EmployerCode, "Inquiry Test Co."), Guid.NewGuid().ToString());
                employer = await created.ReadAsync<EmployerDto>();
                (string Number, string Name, DateOnly? Expiry)[] workers =
                [
                    ("INQ-A", "Inquiry Worker A", new DateOnly(2027, 1, 10)),
                    ("INQ-B", "Inquiry Worker B", Pivot),
                    ("INQ-C", "Inquiry Worker C", new DateOnly(2027, 1, 20)),
                    ("INQ-D", "Inquiry Worker D", null),
                    ("INQ-E", "Inquiry Worker E", Pivot)
                ];
                foreach (var (number, name, expiry) in workers)
                {
                    using var resp = await faisal.PostAsync("api/workers",
                        new SaveWorkerRequest(employer.Id, number, name, "Indian", $"29{Random.Shared.NextInt64(10_000_000, 99_999_999)}", null, new DateOnly(2027, 6, 30), expiry), Guid.NewGuid().ToString());
                    await resp.ReadAsync<WorkerDto>();
                }
            }
            // A contract in force: check-ins then need no over-contract exception, and the bed inquiry has a contract end to show.
            var contracts = await faisal.GetAsync<PagedResult<ContractDto>>($"api/contracts?employerId={employer.Id}");
            if (contracts.TotalCount == 0)
            {
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                using var contract = await faisal.PostAsync("api/contracts", new SaveContractRequest(employer.Id, "CT-INQ", today.AddDays(-30), ContractEnd, 10, null, null, true), Guid.NewGuid().ToString());
                Assert.Equal(HttpStatusCode.Created, contract.StatusCode);
            }
            _employerId = employer.Id;
            return employer.Id;
        }
        finally { Gate.Release(); }
    }

    private static async Task<string[]> NumbersAsync(HttpClient http, string query)
    {
        var page = await http.GetAsync<PagedResult<WorkerBedInquiryRowDto>>($"api/inquiries/worker-beds?{query}&take=200");
        return page.Items.Select(r => r.EmployeeNumber).OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    public static TheoryData<string, string[]> Operators() => new()
    {
        { "expiryOp=GreaterThan&expiryDate=2027-01-15", ["INQ-C"] },
        { "expiryOp=LessThan&expiryDate=2027-01-15", ["INQ-A"] },
        { "expiryOp=Equal&expiryDate=2027-01-15", ["INQ-B", "INQ-E"] },
        { "expiryOp=LessOrEqual&expiryDate=2027-01-15", ["INQ-A", "INQ-B", "INQ-E"] },          // the boundary day is included
        { "expiryOp=GreaterOrEqual&expiryDate=2027-01-15", ["INQ-B", "INQ-C", "INQ-E"] },
        { "expiryOp=NotEqual&expiryDate=2027-01-15", ["INQ-A", "INQ-C", "INQ-D"] },             // a worker without an expiry date is "not equal"
        { "expiryOp=Between&expiryDate=2027-01-10&expiryTo=2027-01-15", ["INQ-A", "INQ-B", "INQ-E"] },   // both ends included
        { "expiryOp=Between&expiryDate=2027-01-11&expiryTo=2027-01-19", ["INQ-B", "INQ-E"] },
        { "expiryOp=Between&expiryDate=2027-01-15&expiryTo=2027-01-15", ["INQ-B", "INQ-E"] },   // a one-day window
        { "expiryOp=lessthan&expiryDate=2027-01-11", ["INQ-A"] },                               // operator names are case-insensitive
        { "", ["INQ-A", "INQ-B", "INQ-C", "INQ-D", "INQ-E"] }
    };

    [Theory]
    [MemberData(nameof(Operators))]
    public async Task Expiry_operators_select_the_expected_workers(string filter, string[] expected)
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var employer = await EmployerAsync(faisal);
        Assert.Equal(expected, await NumbersAsync(faisal, $"employerId={employer}&{filter}"));
    }

    [Fact]
    public async Task Employer_nationality_and_search_filters_apply_server_side()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var employer = await EmployerAsync(faisal);

        var byEmployer = await faisal.GetAsync<PagedResult<WorkerBedInquiryRowDto>>($"api/inquiries/worker-beds?employerId={employer}");
        Assert.Equal(5, byEmployer.TotalCount);
        Assert.All(byEmployer.Items, r => { Assert.Equal(employer, r.EmployerId); Assert.Equal(EmployerCode, r.EmployerCode); Assert.Null(r.BedId); Assert.Null(r.BedEndDate); });

        var indians = await faisal.GetAsync<PagedResult<WorkerBedInquiryRowDto>>($"api/inquiries/worker-beds?employerId={employer}&nationality=Indian");
        Assert.Equal(5, indians.TotalCount);
        var saudis = await faisal.GetAsync<PagedResult<WorkerBedInquiryRowDto>>($"api/inquiries/worker-beds?employerId={employer}&nationality=Saudi");
        Assert.Equal(0, saudis.TotalCount);

        Assert.Equal(["INQ-C"], await NumbersAsync(faisal, $"employerId={employer}&search=Worker C"));

        var paged = await faisal.GetAsync<PagedResult<WorkerBedInquiryRowDto>>($"api/inquiries/worker-beds?employerId={employer}&skip=2&take=2");
        Assert.Equal(5, paged.TotalCount);
        Assert.Equal(2, paged.Items.Count);
        Assert.Equal(["INQ-C", "INQ-D"], paged.Items.Select(r => r.EmployeeNumber).ToArray());   // ordered by name, then number
    }

    [Theory]
    [InlineData("expiryOp=Between&expiryDate=2027-01-10", "expiryTo")]
    [InlineData("expiryOp=Between&expiryDate=2027-01-10&expiryTo=2027-01-09", "expiryTo")]
    [InlineData("expiryOp=Equal", "expiryDate")]
    [InlineData("expiryOp=Around&expiryDate=2027-01-10", "expiryOp")]
    [InlineData("expiryOp=Equal&expiryDate=15-01-2027", "expiryDate")]
    [InlineData("employerId=not-a-guid", "employerId")]
    [InlineData("workerIds=nope", "workerIds")]
    public async Task Bad_filters_are_400_problems_naming_the_field(string query, string field)
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        using var resp = await faisal.GetAsync($"api/inquiries/worker-beds?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Contains(field, (await resp.ReadProblemAsync()).Errors.Keys, StringComparer.OrdinalIgnoreCase);
        using var history = await faisal.GetAsync($"api/inquiries/worker-movements?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, history.StatusCode);
    }

    [Fact]
    public async Task Permissions_follow_the_Inquiries_feature()
    {
        var sami = await factory.AsAsync(TestUsers.Sami);              // Technician: no Inquiries.*
        using var grid = await sami.GetAsync("api/inquiries/worker-beds");
        Assert.Equal(HttpStatusCode.Forbidden, grid.StatusCode);
        using var export = await sami.GetAsync("api/inquiries/worker-beds/export?format=pdf");
        Assert.Equal(HttpStatusCode.Forbidden, export.StatusCode);

        var noor = await factory.AsAsync(TestUsers.Noor);              // Inventory Clerk: Inquiries.View + Export, no ViewSensitive
        var rows = await noor.GetAsync<PagedResult<WorkerBedInquiryRowDto>>("api/inquiries/worker-beds?take=5");
        Assert.NotEmpty(rows.Items);
        Assert.All(rows.Items, r => { Assert.True(r.NationalIdMasked); Assert.StartsWith("******", r.NationalId); });

        var faisal = await factory.AsAsync(TestUsers.Faisal);          // Camp Manager: ViewSensitive
        var unmasked = await faisal.GetAsync<PagedResult<WorkerBedInquiryRowDto>>("api/inquiries/worker-beds?take=5");
        Assert.All(unmasked.Items, r => { Assert.False(r.NationalIdMasked); Assert.DoesNotContain("*", r.NationalId); });
    }

    [Fact]
    public async Task Building_scope_limits_rows_to_the_callers_buildings()
    {
        // A clerk with B1 only: the inquiry lists the workers housed in B1 and nothing else (no unhoused workers, no B2).
        var admin = await factory.AsAsync(TestUsers.Admin);
        var employee = $"IQ{Guid.NewGuid():N}"[..10];
        const string password = "Inquiry-Scope-Pass-1";
        using var created = await admin.PostAsync("api/admin/users",
            new CreateUserRequest(employee, $"{employee}@test.local", "Scoped Clerk", null, password, false, false, ["Inventory Clerk"], ["B1"], null), Guid.NewGuid().ToString());
        created.EnsureSuccessStatusCode();
        var scoped = factory.CreateClient();
        var login = await scoped.LoginAsync(new TestUser(employee, $"{employee}@test.local", "Scoped Clerk", password, ["Inventory Clerk"], ["B1"]));
        scoped.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login.AccessToken);

        var rows = await scoped.GetAsync<PagedResult<WorkerBedInquiryRowDto>>("api/inquiries/worker-beds?take=200");
        Assert.NotEmpty(rows.Items);
        Assert.All(rows.Items, r => { Assert.NotNull(r.BedId); Assert.Equal("B1", r.BuildingCode); Assert.NotNull(r.BedStart); });

        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var all = await faisal.GetAsync<PagedResult<WorkerBedInquiryRowDto>>("api/inquiries/worker-beds?take=200");
        Assert.Contains(all.Items, r => r.BuildingCode == "B2");
        Assert.Contains(all.Items, r => r.BedId is null);
        Assert.True(all.TotalCount > rows.TotalCount);

        var history = await scoped.GetAsync<WorkerMovementInquiryResultDto>("api/inquiries/worker-movements?take=200");
        Assert.NotEmpty(history.Items);
        Assert.All(history.Items, m => Assert.True((m.FromLocation ?? "").StartsWith("B1 /") || (m.ToLocation ?? "").StartsWith("B1 /"), $"{m.MovementNumber}: {m.FromLocation} -> {m.ToLocation}"));
        var whole = await faisal.GetAsync<WorkerMovementInquiryResultDto>("api/inquiries/worker-movements?take=200");
        Assert.True(whole.TotalMovements > history.TotalMovements);
    }

    [Fact]
    public async Task Movement_history_pairs_each_stay_with_its_end()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var employer = await EmployerAsync(faisal);
        var worker = (await faisal.GetAsync<PagedResult<WorkerDto>>("api/workers?search=INQ-C")).Items.Single(w => w.EmployeeNumber == "INQ-C");
        var b1 = await faisal.BuildingAsync("B1");
        var snapshot = await faisal.SnapshotAsync(b1.Id);
        var free = snapshot.Beds.Where(b => b.Status == Accommodation.Contracts.BedStatus.Available).Take(2).ToList();
        Assert.Equal(2, free.Count);

        try
        {
            using var checkIn = await faisal.PostAsync("api/movements", new RequestMovementRequest(MovementType.CheckIn, worker.Id, free[0].Id, "Inquiry test arrival", null, null), Guid.NewGuid().ToString());
            checkIn.EnsureSuccessStatusCode();
            using var transfer = await faisal.PostAsync("api/movements", new RequestMovementRequest(MovementType.Transfer, worker.Id, free[1].Id, "Inquiry test transfer", null, null), Guid.NewGuid().ToString());
            transfer.EnsureSuccessStatusCode();

            // While housed: the bed inquiry shows the second bed, its start is the transfer, its end date the expected check-out.
            var housed = (await faisal.GetAsync<PagedResult<WorkerBedInquiryRowDto>>($"api/inquiries/worker-beds?employerId={employer}&search=INQ-C")).Items.Single();
            Assert.Equal(free[1].Id, housed.BedId);
            Assert.Equal("B1", housed.BuildingCode);
            Assert.NotNull(housed.FloorName);
            Assert.NotNull(housed.BedStart);
            Assert.Equal(new DateOnly(2027, 6, 30), housed.BedEndDate);
            Assert.Equal("CT-INQ", housed.ContractNumber);
            Assert.Equal(ContractEnd, housed.ContractEnd);

            using var checkOut = await faisal.PostAsync("api/movements", new RequestMovementRequest(MovementType.CheckOut, worker.Id, null, "Inquiry test departure", null, null), Guid.NewGuid().ToString());
            checkOut.EnsureSuccessStatusCode();

            var history = await faisal.GetAsync<WorkerMovementInquiryResultDto>($"api/inquiries/worker-movements?workerIds={worker.Id}");
            Assert.Equal(1, history.TotalWorkers);
            Assert.Equal(3, history.TotalMovements);
            Assert.Equal([MovementType.CheckIn, MovementType.Transfer, MovementType.CheckOut], history.Items.Select(m => m.Type).ToArray());   // oldest first
            var stays = history.Items;
            Assert.Null(stays[0].FromLocation);
            Assert.Equal(stays[0].ToLocation, stays[1].FromLocation);
            Assert.Equal(stays[1].Start, stays[0].End);                 // the transfer ended the first stay
            Assert.Equal(stays[2].Start, stays[1].End);                 // the check-out ended the second
            Assert.Null(stays[2].End);
            Assert.All(stays, m => { Assert.Equal(MovementStatus.Executed, m.Status); Assert.Equal(TestUsers.Faisal.FullName, m.RecordedBy); Assert.StartsWith("Inquiry test", m.Reason); });

            // The same rows by employer, and the employer filter combined with the worker picker.
            var byEmployer = await faisal.GetAsync<WorkerMovementInquiryResultDto>($"api/inquiries/worker-movements?employerId={employer}");
            Assert.Equal(1, byEmployer.TotalWorkers);
            Assert.Equal(3, byEmployer.TotalMovements);
            var none = await faisal.GetAsync<WorkerMovementInquiryResultDto>($"api/inquiries/worker-movements?employerId={employer}&expiryOp=GreaterThan&expiryDate=2027-01-20");
            Assert.Equal(0, none.TotalWorkers);
            Assert.Empty(none.Items);
        }
        finally
        {
            var current = await faisal.GetAsync<WorkerDto>($"api/workers/{worker.Id}");
            if (current.BedId is not null)
                using (await faisal.PostAsync("api/movements", new RequestMovementRequest(MovementType.CheckOut, worker.Id, null, "cleanup", null, null), Guid.NewGuid().ToString())) { }
        }
    }

    [Theory]
    [InlineData("worker-beds", "pdf")]
    [InlineData("worker-beds", "xlsx")]
    [InlineData("worker-beds", "csv")]
    [InlineData("worker-movements", "pdf")]
    [InlineData("worker-movements", "xlsx")]
    [InlineData("worker-movements", "csv")]
    public async Task Exports_render_in_every_format(string inquiry, string format)
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        using var resp = await faisal.GetAsync($"api/inquiries/{inquiry}/export?format={format}");
        Assert.True(resp.IsSuccessStatusCode, $"{inquiry}/{format} -> {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        var fileName = resp.Content.Headers.ContentDisposition?.FileNameStar ?? resp.Content.Headers.ContentDisposition?.FileName ?? "";
        Assert.StartsWith(inquiry + "-", fileName);
        Assert.EndsWith("." + format, fileName);
        switch (format)
        {
            case "pdf":
                Assert.Equal("application/pdf", resp.Content.Headers.ContentType?.MediaType);
                Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
                break;
            case "xlsx":
                Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", resp.Content.Headers.ContentType?.MediaType);
                Assert.Equal(0x4B50, BitConverter.ToUInt16(bytes, 0));      // PK zip header
                break;
            default:
                Assert.Equal("text/csv", resp.Content.Headers.ContentType?.MediaType);
                break;
        }
    }

    [Fact]
    public async Task Export_carries_the_filters_the_company_and_the_language()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var employer = await EmployerAsync(faisal);

        using var en = await faisal.GetAsync($"api/inquiries/worker-beds/export?format=csv&employerId={employer}&expiryOp=Between&expiryDate=2027-01-10&expiryTo=2027-01-15");
        var csv = (await en.Content.ReadAsStringAsync()).Replace("\r", "");
        Assert.StartsWith("\uFEFFCPC Holding\nWorker data with bed end date,", csv);   // company line first
        Assert.Contains("Employer: Inquiry Test Co. · ID / Iqama expiry: 2027-01-10 – 2027-01-15", csv);
        Assert.Contains("\nEmployee no.,", csv.Replace("Employee number", "Employee no."));
        var rows = csv.Split('\n').Where(l => l.StartsWith("INQ-")).Select(l => l.Split(',')[0]).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(["INQ-A", "INQ-B", "INQ-E"], rows);
        Assert.Contains("Total,3 workers", csv);
        Assert.Contains("Workers,3", csv);

        using var ar = await faisal.GetAsync($"api/inquiries/worker-beds/export?format=csv&lang=ar&employerId={employer}&expiryOp=Equal&expiryDate=2027-01-15");
        var arabic = (await ar.Content.ReadAsStringAsync()).Replace("\r", "");
        Assert.Contains("بيانات العمال وتاريخ انتهاء السرير", arabic);        // title
        Assert.Contains("الرقم الوظيفي", arabic);                               // column heading
        Assert.StartsWith("﻿شركة CPC القابضة\n", arabic);                 // company line first
        Assert.Contains("INQ-B", arabic);
        Assert.DoesNotContain("INQ-A", arabic);

        using var pdf = await faisal.GetAsync($"api/inquiries/worker-movements/export?format=pdf&lang=ar&employerId={employer}");
        Assert.True(pdf.IsSuccessStatusCode);
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync(), 0, 5));
    }
}
