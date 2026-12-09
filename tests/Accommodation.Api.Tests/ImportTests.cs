using System.Net;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Import;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Workers;
using ClosedXML.Excel;

namespace Accommodation.Api.Tests;

/// <summary>
/// Excel migration: templates download, a dry run writes nothing and reconciles counts, the real run loads the
/// rows in one transaction, duplicate identity numbers are rejected, existing employee numbers are linked and the
/// employer's contract limit applies to the beds in the file.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ImportTests(ApiFactory factory)
{
    private static string Suffix() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    /// <summary>Builds a workbook in memory: one sheet per (name, headers, rows) and returns it as the import request.</summary>
    private static ImportRequest Workbook(bool dryRun, params (string Sheet, string[] Headers, object?[][] Rows)[] sheets)
    {
        using var wb = new XLWorkbook();
        foreach (var (name, headers, rows) in sheets)
        {
            var ws = wb.AddWorksheet(name);
            for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
            for (var r = 0; r < rows.Length; r++)
                for (var c = 0; c < rows[r].Length; c++)
                {
                    var cell = ws.Cell(r + 2, c + 1);
                    switch (rows[r][c])
                    {
                        case null: break;
                        case int i: cell.Value = i; break;
                        case decimal m: cell.Value = m; break;
                        case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); break;
                        case bool b: cell.Value = b; break;
                        default: cell.Value = rows[r][c]!.ToString(); break;
                    }
                }
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new ImportRequest("test.xlsx", Convert.ToBase64String(ms.ToArray()), dryRun);
    }

    private static readonly string[] StructureHeaders = ["Site code", "Site name", "City", "Building code", "Building name", "Floor number", "Floor name", "Room number", "Room type", "Capacity", "Bed code", "Bed status"];
    /// <summary>The template as downloaded: the Arabic name columns are optional, so files in the older <see cref="StructureHeaders"/> layout still import.</summary>
    private static readonly string[] StructureTemplateHeaders = ["Site code", "Site name", "Site name (Arabic)", "City", "Building code", "Building name", "Building name (Arabic)", "Floor number", "Floor name", "Floor name (Arabic)", "Room number", "Room type", "Capacity", "Bed code", "Bed status"];
    private static readonly string[] WorkerHeaders = ["Employee number", "Full name", "Employer code", "Nationality", "National ID", "Phone", "Expected check-out", "Building code", "Room number", "Bed code"];

    private static async Task<ImportResult> ImportAsync(HttpClient http, ImportDataset dataset, ImportRequest request)
    {
        using var resp = await http.PostAsync($"api/import/{dataset}", request, Guid.NewGuid().ToString());
        return await resp.ReadAsync<ImportResult>();
    }

    /// <summary>A fresh building with one room of the given beds, created by the structure import as the administrator.</summary>
    private static async Task<string> NewBuildingAsync(HttpClient admin, string suffix, params string[] beds)
    {
        var code = $"T{suffix}";
        var rows = beds.Select(b => new object?[] { $"S{suffix}", "Test site", "Riyadh", code, $"Test building {suffix}", 1, null, "101", "Standard", beds.Length, b, "Available" }).ToArray();
        var result = await ImportAsync(admin, ImportDataset.Structure, Workbook(false, ("Structure", StructureHeaders, rows)));
        Assert.True(result.Committed, string.Join(" | ", result.Rows.Select(r => r.Message)));
        return code;
    }

    /// <summary>An employer with one contract in force for the given number of beds, via the employers import.</summary>
    private static async Task<string> NewEmployerAsync(HttpClient admin, string suffix, int beds)
    {
        var code = $"E{suffix}";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await ImportAsync(admin, ImportDataset.Employers, Workbook(false,
            ("Employers", ["Employer code", "Employer name"], [[code, $"Test Employer {suffix}"]]),
            ("Contracts", ["Employer code", "Contract number", "Start date", "End date", "Contracted beds", "Buildings", "Active", "Notes"],
                [[code, $"CT-T-{suffix}", today.AddMonths(-1), today.AddYears(1), beds, "B1", "yes", "import test"]])));
        Assert.True(result.Committed, string.Join(" | ", result.Rows.Select(r => r.Message)));
        return code;
    }

    [Fact]
    public async Task Templates_download_per_permission_and_datasets_are_listed_in_cutover_order()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);          // camp manager: every Edit but Settings
        var sami = await factory.AsAsync(TestUsers.Sami);              // technician: Maintenance.Edit only

        var all = await admin.GetAsync<List<ImportDatasetDto>>("api/import/datasets");
        Assert.Equal([ImportDataset.Structure, ImportDataset.Employers, ImportDataset.Workers, ImportDataset.Assets, ImportDataset.Maintenance], all.Select(d => d.Dataset));
        Assert.Equal(["Employers", "Contracts"], all.Single(d => d.Dataset == ImportDataset.Employers).Sheets);

        var manager = await faisal.GetAsync<List<ImportDatasetDto>>("api/import/datasets");
        Assert.DoesNotContain(manager, d => d.Dataset == ImportDataset.Structure);
        Assert.Equal(4, manager.Count);
        var tech = await sami.GetAsync<List<ImportDatasetDto>>("api/import/datasets");
        Assert.Equal(ImportDataset.Maintenance, Assert.Single(tech).Dataset);

        using var template = await admin.GetAsync("api/import/structure/template");
        Assert.Equal(HttpStatusCode.OK, template.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", template.Content.Headers.ContentType?.MediaType);
        Assert.Contains("migration-structure-template.xlsx", template.Content.Headers.ContentDisposition?.FileName ?? template.Content.Headers.ContentDisposition?.FileNameStar);
        using var wb = new XLWorkbook(await template.Content.ReadAsStreamAsync());
        var sheet = wb.Worksheet("Structure");
        Assert.Equal(StructureTemplateHeaders, sheet.Row(1).CellsUsed().Select(c => c.GetString()));
        Assert.Contains(wb.Worksheets, w => w.Name == "How to fill");

        using var forbidden = await faisal.GetAsync("api/import/structure/template");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var forbiddenImport = await sami.PostAsync("api/import/workers", Workbook(true, ("Workers", WorkerHeaders, [])), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenImport.StatusCode);
        using var unknown = await admin.GetAsync("api/import/invoices/template");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Structure_dry_run_writes_nothing_then_the_real_run_creates_the_hierarchy_idempotently()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var suffix = Suffix();
        var code = $"T{suffix}";
        object?[][] rows =
        [
            [$"S{suffix}", "Import site", "Jeddah", code, "Imported building", 0, "Ground", "G01", "Supervisor", 2, "A", "Available"],
            [$"S{suffix}", null, null, code, null, 0, null, "G01", null, null, "B", "OutOfService"],
            [$"S{suffix}", null, null, code, null, 1, null, "101", null, null, "A", null],
            [$"S{suffix}", null, null, code, null, 1, null, "101", null, null, "B", null]
        ];

        var dry = await ImportAsync(admin, ImportDataset.Structure, Workbook(true, ("Structure", StructureHeaders, rows)));
        Assert.True(dry.DryRun); Assert.False(dry.Committed); Assert.True(dry.Clean);
        Assert.Equal(4, dry.Created);
        var group = Assert.Single(dry.Groups);
        Assert.Equal(code, group.Group);
        Assert.Equal(0, group.ExistingBefore);
        Assert.Equal(4, group.ExpectedAfter);
        Assert.DoesNotContain(await admin.GetAsync<List<BuildingDto>>("api/buildings/mine"), b => b.Code == code);

        var real = await ImportAsync(admin, ImportDataset.Structure, Workbook(false, ("Structure", StructureHeaders, rows)));
        Assert.True(real.Committed);
        var building = Assert.Single(await admin.GetAsync<List<BuildingDto>>("api/buildings/mine"), b => b.Code == code);
        var snapshot = await admin.SnapshotAsync(building.Id);
        Assert.Equal(2, snapshot.Floors.Count);
        Assert.Equal(2, snapshot.Rooms.Count);
        Assert.Equal(4, snapshot.Beds.Count);
        Assert.Equal(RoomType.Supervisor, snapshot.Rooms.Single(r => r.Number == "G01").Type);
        Assert.Equal(2, snapshot.Rooms.Single(r => r.Number == "101").Capacity);          // defaulted to the bed count
        Assert.Equal(BedStatus.OutOfService, snapshot.Beds.Single(b => b.Code == "B" && b.RoomId == snapshot.Rooms.Single(r => r.Number == "G01").Id).Status);

        var again = await ImportAsync(admin, ImportDataset.Structure, Workbook(false, ("Structure", StructureHeaders, rows)));
        Assert.True(again.Committed);
        Assert.Equal(0, again.Created);
        Assert.Equal(4, again.Skipped);
        Assert.Equal(4, Assert.Single(again.Groups).ExistingBefore);

        // A duplicate bed and a room moved to another floor are errors, and the whole file is refused.
        object?[][] bad = [rows[0], rows[0], [$"S{suffix}", null, null, code, null, 2, null, "101", null, null, "C", null]];
        var refused = await ImportAsync(admin, ImportDataset.Structure, Workbook(false, ("Structure", StructureHeaders, bad)));
        Assert.False(refused.Committed);
        Assert.Equal(2, refused.Errors);
        Assert.Contains(refused.Rows, r => r.Status == ImportRowStatus.Error && r.Message!.Contains("appears twice"));
        Assert.Contains(refused.Rows, r => r.Status == ImportRowStatus.Error && r.Message!.Contains("already exists on floor"));
        Assert.Equal(4, (await admin.SnapshotAsync(building.Id)).Beds.Count);

        using var missingColumn = await admin.PostAsync("api/import/structure", Workbook(true, ("Structure", ["Site code", "Building code"], [["S", "B"]])), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, missingColumn.StatusCode);
        Assert.Contains("missing the column", (await missingColumn.ReadProblemAsync()).Errors["File"][0]);
    }

    [Fact]
    public async Task Employers_and_contracts_import_creates_updates_and_refreshes_the_employer_summary()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var suffix = Suffix();
        var code = await NewEmployerAsync(admin, suffix, 2);

        var employer = Assert.Single(await admin.GetAsync<List<EmployerDto>>("api/employers"), e => e.Code == code);
        Assert.Equal(2, employer.ContractedBeds);
        var contracts = await admin.GetAsync<PagedResult<ContractDto>>($"api/contracts?employerId={employer.Id}");
        var contract = Assert.Single(contracts.Items);
        Assert.Equal($"CT-T-{suffix}", contract.Number);
        Assert.Equal("B1", Assert.Single(contract.Buildings).Code);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var updated = await ImportAsync(admin, ImportDataset.Employers, Workbook(false,
            ("Employers", ["Employer code", "Employer name"], [[code, $"Test Employer {suffix}"]]),
            ("Contracts", ["Employer code", "Contract number", "Start date", "End date", "Contracted beds", "Buildings", "Active", "Notes"],
                [[code, $"CT-T-{suffix}", today.AddMonths(-1), today.AddYears(1), 5, "B1, B2", "yes", null],
                 ["NOPE", "CT-X", today, today.AddDays(-1), 1, "B7", "yes", null]])));
        Assert.False(updated.Committed);
        var error = Assert.Single(updated.Rows, r => r.Status == ImportRowStatus.Error);
        Assert.Contains("Employer NOPE does not exist", error.Message);
        Assert.Contains("end date must not be before", error.Message);
        Assert.Contains("Unknown building code(s): B7", error.Message);
        Assert.Equal(2, (await admin.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Code == code).ContractedBeds);

        var clean = await ImportAsync(admin, ImportDataset.Employers, Workbook(false,
            ("Employers", ["Employer code", "Employer name"], [[code, $"Test Employer {suffix}"]]),
            ("Contracts", ["Employer code", "Contract number", "Start date", "End date", "Contracted beds", "Buildings", "Active", "Notes"],
                [[code, $"CT-T-{suffix}", today.AddMonths(-1), today.AddYears(1), 5, "B1, B2", "yes", null]])));
        Assert.True(clean.Committed);
        Assert.Equal(1, clean.Updated);
        Assert.Equal(1, clean.Skipped);
        Assert.Equal(5, (await admin.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Code == code).ContractedBeds);
        Assert.Equal(2, Assert.Single((await admin.GetAsync<PagedResult<ContractDto>>($"api/contracts?employerId={employer.Id}")).Items).Buildings.Count);
    }

    [Fact]
    public async Task Worker_import_rejects_duplicate_ids_applies_contract_limits_links_existing_numbers_and_houses_workers()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var suffix = Suffix();
        var building = await NewBuildingAsync(admin, suffix, "A", "B", "C");
        var employer = await NewEmployerAsync(admin, suffix, 2);                       // room for two housed workers
        var seeded = (await faisal.GetAsync<PagedResult<WorkerDto>>("api/workers?take=1&buildingCode=B1")).Items[0];
        string W(int n) => $"W{suffix}{n}";

        // Dry run: duplicate ID inside the file, an ID that belongs to a seeded worker, and one bed over the contract.
        object?[][] bad =
        [
            [W(1), "Worker One", employer, "Indian", $"3{suffix}01", "0550000001", null, building, "101", "A"],
            [W(2), "Worker Two", employer, "Nepali", $"3{suffix}02", null, null, building, "101", "B"],
            [W(3), "Worker Three", employer, null, $"3{suffix}01", null, null, null, null, null],
            [W(4), "Worker Four", employer, null, seeded.NationalId, null, null, null, null, null],
            [W(5), "Worker Five", employer, null, $"3{suffix}05", null, null, building, "101", "C"]
        ];
        var dry = await ImportAsync(faisal, ImportDataset.Workers, Workbook(true, ("Workers", WorkerHeaders, bad)));
        Assert.False(dry.Committed);
        Assert.Equal(3, dry.Errors);
        Assert.Contains("appears twice", dry.Rows.Single(r => r.Key == W(3)).Message);
        Assert.Contains($"already belongs to employee {seeded.EmployeeNumber}", dry.Rows.Single(r => r.Key == W(4)).Message);
        Assert.Contains("no bed left for this row", dry.Rows.Single(r => r.Key == W(5)).Message);
        var group = dry.Groups.Single(g => g.Group == building);
        Assert.Equal(0, group.ExistingBefore);
        Assert.Equal(2, group.ExpectedAfter);
        Assert.Empty((await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={W(1)}")).Items);

        // Clean file: both workers housed (every imported test worker keeps a bed, so the other suites' "unhoused worker" picks are unaffected).
        object?[][] good = [bad[0], bad[1]];
        var real = await ImportAsync(faisal, ImportDataset.Workers, Workbook(false, ("Workers", WorkerHeaders, good)));
        Assert.True(real.Committed, string.Join(" | ", real.Rows.Select(r => r.Message)));
        Assert.Equal(2, real.Created);
        var b = (await faisal.GetAsync<List<BuildingDto>>("api/buildings/mine")).Single(x => x.Code == building);
        var beds = (await faisal.SnapshotAsync(b.Id)).Beds;
        Assert.Equal(BedStatus.Occupied, beds.Single(x => x.Code == "A").Status);
        Assert.Equal(W(1), beds.Single(x => x.Code == "A").WorkerEmployeeNumber);
        Assert.Equal(BedStatus.Occupied, beds.Single(x => x.Code == "B").Status);
        Assert.Equal(BedStatus.Available, beds.Single(x => x.Code == "C").Status);
        var one = Assert.Single((await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={W(1)}")).Items);
        Assert.NotNull(one.CheckedInAt);
        Assert.Equal($"3{suffix}01", one.NationalId);
        var history = await faisal.GetAsync<PagedResult<Accommodation.Contracts.Movements.MovementDto>>($"api/workers/{one.Id}/movements");
        Assert.Contains(history.Items, m => m.Type == Accommodation.Contracts.Movements.MovementType.CheckIn && m.Status == Accommodation.Contracts.Movements.MovementStatus.Executed);

        // The same employee number again is linked, not duplicated: master data refreshed, the occupied bed kept.
        object?[][] link = [[W(1), "Worker One Renamed", employer, "Indian", $"3{suffix}01", "0559999999", null, building, "101", "C"]];
        var linked = await ImportAsync(faisal, ImportDataset.Workers, Workbook(false, ("Workers", WorkerHeaders, link)));
        Assert.True(linked.Committed);
        Assert.Equal(0, linked.Created);
        Assert.Equal(1, linked.Linked);
        Assert.Contains("Already occupies", linked.Rows[0].Message);
        var renamed = Assert.Single((await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={W(1)}")).Items);
        Assert.Equal("Worker One Renamed", renamed.FullName);
        Assert.Equal("0559999999", renamed.Phone);
        Assert.Equal(one.BedId, renamed.BedId);

        // Camp manager without access to the building cannot house workers there.
        var ali = await factory.AsAsync(TestUsers.Ali);                                 // technician: no Workers.Edit at all
        using var forbidden = await ali.PostAsync("api/import/workers", Workbook(true, ("Workers", WorkerHeaders, good)), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Asset_import_creates_updates_and_validates()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var tag = $"IMP-{Suffix()}";
        string[] headers = ["Tag", "Name", "Category", "Status", "Building code", "Room number", "Bed code", "Serial number", "Manufacturer", "Model", "Purchase date", "Purchase cost", "Warranty end", "Notes"];
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var created = await ImportAsync(faisal, ImportDataset.Assets, Workbook(false, ("Assets", headers,
            [[tag, "Imported water heater", "Plumbing", null, "B1", "102", null, "WH-1", "Ariston", "pro1 r 80", today.AddYears(-1), 950.5m, today.AddYears(1), null]])));
        Assert.True(created.Committed, string.Join(" | ", created.Rows.Select(r => r.Message)));
        Assert.Equal(1, created.Created);
        var asset = Assert.Single((await faisal.GetAsync<PagedResult<Accommodation.Contracts.Assets.AssetDto>>($"api/assets?search={tag}")).Items);
        Assert.Equal("102", asset.RoomNumber);
        Assert.Equal(Accommodation.Contracts.Assets.AssetCategory.Plumbing, asset.Category);
        Assert.Equal(950.5m, asset.PurchaseCost);

        var updated = await ImportAsync(faisal, ImportDataset.Assets, Workbook(false, ("Assets", headers,
            [[tag, "Imported water heater (moved)", "Plumbing", "OutOfService", "B1", "103", null, null, null, null, null, null, null, null]])));
        Assert.Equal(1, updated.Updated);
        var moved = Assert.Single((await faisal.GetAsync<PagedResult<Accommodation.Contracts.Assets.AssetDto>>($"api/assets?search={tag}")).Items);
        Assert.Equal("103", moved.RoomNumber);
        Assert.Equal(Accommodation.Contracts.Assets.AssetStatus.OutOfService, moved.Status);
        Assert.Equal("Ariston", moved.Manufacturer);                                       // blanks leave existing values alone

        var bad = await ImportAsync(faisal, ImportDataset.Assets, Workbook(true, ("Assets", headers,
            [[$"{tag}-2", "No such category", "Rocket", null, "B1", "999", null, null, null, null, today, -5m, today.AddYears(-2), null]])));
        var error = Assert.Single(bad.Rows);
        Assert.Equal(ImportRowStatus.Error, error.Status);
        Assert.Contains("Category must be one of", error.Message);
        Assert.Contains("Room 999 does not exist", error.Message);
        Assert.Contains("cannot be negative", error.Message);
        Assert.Contains("warranty cannot end before", error.Message);
    }

    [Fact]
    public async Task Maintenance_import_numbers_the_backlog_assigns_technicians_and_skips_duplicates()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var marker = Suffix();
        string[] headers = ["Building code", "Room number", "Bed code", "Asset tag", "Category", "Priority", "Status", "Description", "Reported at", "Reported by", "Technician employee number", "Due at", "Affects bed availability", "Legacy reference"];
        object?[][] rows =
        [
            ["B1", "201", null, null, "HVAC", "High", "Assigned", $"AC not cooling {marker}", "2026-11-28 09:30", "Camp supervisor", TestUsers.Ali.EmployeeNumber, null, "no", "TKT-1"],
            ["B1", "202", null, null, "Plumbing", null, null, $"Leaking tap {marker}", null, null, null, null, "no", null],
            ["B1", "202", null, null, "Plumbing", null, null, $"Leaking tap {marker}", null, null, null, null, "no", "TKT-dup"],
            ["B1", "203", null, null, "Electrical", "Urgent", "InProgress", $"Sparks {marker}", null, null, null, null, "no", null]
        ];
        var dry = await ImportAsync(faisal, ImportDataset.Maintenance, Workbook(true, ("Requests", headers, rows)));
        Assert.False(dry.Committed);
        Assert.Equal(1, dry.Errors);
        Assert.Contains("needs a Technician", dry.Rows.Single(r => r.Status == ImportRowStatus.Error).Message);
        Assert.Equal(1, dry.Skipped);
        Assert.Empty((await faisal.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?search={marker}")).Items);

        var real = await ImportAsync(faisal, ImportDataset.Maintenance, Workbook(false, ("Requests", headers, rows[..3])));
        Assert.True(real.Committed, string.Join(" | ", real.Rows.Select(r => r.Message)));
        Assert.Equal(2, real.Created);
        Assert.All(real.Rows.Where(r => r.Status == ImportRowStatus.Created), r => Assert.StartsWith($"MR-{DateTime.UtcNow.Year}-", r.Key));
        var listed = (await faisal.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?search={marker}")).Items;
        Assert.Equal(2, listed.Count);
        var ac = listed.Single(r => r.RoomNumber == "201");
        Assert.Equal(MaintenanceStatus.Assigned, ac.Status);
        Assert.Equal(TestUsers.Ali.FullName, ac.TechnicianName);
        Assert.Equal(MaintenancePriority.High, ac.Priority);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 9, 30, 0, TimeSpan.Zero), ac.ReportedAt);
        Assert.Equal(MaintenanceStatus.New, listed.Single(r => r.RoomNumber == "202").Status);

        var again = await ImportAsync(faisal, ImportDataset.Maintenance, Workbook(false, ("Requests", headers, rows[..2])));
        Assert.Equal(0, again.Created);
        Assert.Equal(2, again.Skipped);
        Assert.Equal(2, (await faisal.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?search={marker}")).Items.Count);
    }
}
