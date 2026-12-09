using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Public;
using Accommodation.Contracts.Setup;
using Accommodation.Contracts.Workers;
using ClosedXML.Excel;

namespace Accommodation.Api.Tests;

/// <summary>
/// The Setup reference lists: the office manages them through the API, the writers that store a code (rooms, workers,
/// maintenance requests, assets, the public QR form, the Excel import) accept only an active item, and names or
/// Arabic names are accepted in place of the code.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SetupTests(ApiFactory factory)
{
    private static string Suffix() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<LookupItemDto> CreateAsync(HttpClient http, LookupKind kind, SaveLookupItemRequest r)
    {
        using var resp = await http.PostAsync($"api/setup/lookups/{kind}", r, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return await resp.ReadAsync<LookupItemDto>();
    }

    [Fact]
    public async Task Built_in_lists_are_seeded_and_every_user_can_read_them()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);                       // technician: no Setup permission at all
        var all = await ali.GetAsync<List<LookupItemDto>>("api/setup/lookups");
        Assert.Contains(all, x => x.Kind == LookupKind.RoomType && x.Code == RoomType.Isolation && x.IsBuiltIn);
        Assert.Contains(all, x => x.Kind == LookupKind.MaintenanceCategory && x.Code == MaintenanceCategory.HVAC && x.Name == "Air conditioning" && x.NameAr == "تكييف");
        Assert.Contains(all, x => x.Kind == LookupKind.WorkerCategory && x.Code == WorkerCategory.Supervisor);
        Assert.Contains(all, x => x.Kind == LookupKind.Nationality && x.Code == "Indian");
        var model = Assert.Single(all, x => x.Kind == LookupKind.AssetModel && x.Code == "PRO1 R 80");
        Assert.Equal("Ariston", model.ParentCode);

        var roomTypes = await ali.GetAsync<List<LookupItemDto>>("api/setup/lookups/RoomType");
        Assert.True(roomTypes.Single(x => x.Code == RoomType.Standard).UsageCount > 0, "the demo estate has standard rooms");

        using var forbidden = await ali.PostAsync("api/setup/lookups/RoomType", new SaveLookupItemRequest("Vip", "VIP"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var unknownKind = await ali.GetAsync("api/setup/lookups/Colours");
        Assert.Equal(HttpStatusCode.NotFound, unknownKind.StatusCode);
    }

    [Fact]
    public async Task Items_are_created_renamed_retired_and_deleted_under_the_code_rules()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);                 // Camp Manager: Setup.Edit, no Delete
        var admin = await factory.AsAsync(TestUsers.Admin);
        var code = $"Pest{Suffix()}";

        var created = await CreateAsync(faisal, LookupKind.MaintenanceCategory, new SaveLookupItemRequest(code.ToLowerInvariant(), "Pest control", "مكافحة الحشرات", 75));
        Assert.Equal(code.ToLowerInvariant(), created.Code);                  // stored as typed, matched case-insensitively
        Assert.False(created.IsBuiltIn);
        Assert.True(created.IsActive);

        using var duplicate = await faisal.PostAsync("api/setup/lookups/MaintenanceCategory", new SaveLookupItemRequest(code.ToUpperInvariant(), "Again"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var badCode = await faisal.PostAsync("api/setup/lookups/MaintenanceCategory", new SaveLookupItemRequest("Pest control", "Spaces"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, badCode.StatusCode);
        Assert.Contains("one word", (await badCode.ReadProblemAsync()).Errors["Code"][0]);
        using var noName = await faisal.PostAsync("api/setup/lookups/MaintenanceCategory", new SaveLookupItemRequest($"X{Suffix()}", " "), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        using var parentOnModels = await faisal.PostAsync("api/setup/lookups/MaintenanceCategory", new SaveLookupItemRequest($"X{Suffix()}", "Child", ParentId: created.Id), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, parentOnModels.StatusCode);

        // Rename and retire; the code is fixed.
        using var renamed = await faisal.PutAsJsonAsync($"api/setup/lookups/MaintenanceCategory/{created.Id}",
            new SaveLookupItemRequest("Ignored", "Pest control & fumigation", null, 80, IsActive: false), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var retired = await renamed.ReadAsync<LookupItemDto>();
        Assert.Equal(created.Code, retired.Code);
        Assert.Equal("Pest control & fumigation", retired.Name);
        Assert.Null(retired.NameAr);
        Assert.False(retired.IsActive);

        // Built-in items can be retired but never deleted.
        var hvac = (await faisal.GetAsync<List<LookupItemDto>>("api/setup/lookups/MaintenanceCategory")).Single(x => x.Code == MaintenanceCategory.HVAC);
        using var notAllowed = await faisal.DeleteAsync($"api/setup/lookups/MaintenanceCategory/{hvac.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, notAllowed.StatusCode);
        using var builtIn = await admin.DeleteAsync($"api/setup/lookups/MaintenanceCategory/{hvac.Id}");
        Assert.Equal(HttpStatusCode.Conflict, builtIn.StatusCode);
        Assert.Equal("Built-in item cannot be deleted", (await builtIn.ReadProblemAsync()).Title);

        using var deleted = await admin.DeleteAsync($"api/setup/lookups/MaintenanceCategory/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var gone = await admin.DeleteAsync($"api/setup/lookups/MaintenanceCategory/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Rooms_accept_only_active_room_types_and_resolve_names_to_codes()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var suffix = Suffix();
        // A building of its own, so the demo estate's room counts (asserted elsewhere) stay untouched.
        var site = await (await faisal.PostAsync("api/estate/sites", new SaveSiteRequest($"SU{suffix}", "Setup test site", null), Guid.NewGuid().ToString())).ReadAsync<SiteDetailDto>();
        var b1 = (await (await faisal.PostAsync("api/estate/buildings", new SaveBuildingRequest(site.Id, $"SU{suffix}", "Setup test building"), Guid.NewGuid().ToString())).ReadAsync<EstateBuildingDto>()).Building;
        var floorId = (await (await faisal.PostAsync($"api/estate/buildings/{b1.Id}/floors", new SaveFloorRequest(0, null), Guid.NewGuid().ToString())).ReadAsync<FloorDto>()).Id;

        var vip = await CreateAsync(faisal, LookupKind.RoomType, new SaveLookupItemRequest($"Vip{suffix}", $"VIP {suffix}", $"كبار الشخصيات {suffix}"));

        // The code, the English name and the Arabic name all resolve to the stored code, whatever the case.
        var byCode = await (await faisal.PostAsync($"api/estate/buildings/{b1.Id}/rooms", new SaveRoomRequest(floorId, $"V{suffix}1", vip.Code.ToUpperInvariant(), 1), Guid.NewGuid().ToString())).ReadAsync<RoomDto>();
        Assert.Equal(vip.Code, byCode.Type);
        var byName = await (await faisal.PostAsync($"api/estate/buildings/{b1.Id}/rooms", new SaveRoomRequest(floorId, $"V{suffix}2", vip.Name, 1), Guid.NewGuid().ToString())).ReadAsync<RoomDto>();
        Assert.Equal(vip.Code, byName.Type);
        var byArabic = await (await faisal.PostAsync($"api/estate/buildings/{b1.Id}/rooms", new SaveRoomRequest(floorId, $"V{suffix}3", vip.NameAr!, 1), Guid.NewGuid().ToString())).ReadAsync<RoomDto>();
        Assert.Equal(vip.Code, byArabic.Type);

        using var unknown = await faisal.PostAsync($"api/estate/buildings/{b1.Id}/rooms", new SaveRoomRequest(floorId, $"V{suffix}4", "Penthouse", 1), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var problem = await unknown.ReadProblemAsync();
        Assert.Contains("Setup › Room types", problem.Errors["Type"][0]);

        // The type is in use now: deleting is refused with the count, retiring hides it from new rooms only.
        var listed = (await faisal.GetAsync<List<LookupItemDto>>("api/setup/lookups/RoomType")).Single(x => x.Id == vip.Id);
        Assert.Equal(3, listed.UsageCount);
        var admin = await factory.AsAsync(TestUsers.Admin);
        using var inUse = await admin.DeleteAsync($"api/setup/lookups/RoomType/{vip.Id}");
        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);
        Assert.Equal("Item is in use", (await inUse.ReadProblemAsync()).Title);        // the Testing environment replaces Detail with the exception text

        using var retire = await faisal.PutAsJsonAsync($"api/setup/lookups/RoomType/{vip.Id}", new SaveLookupItemRequest(vip.Code, vip.Name, vip.NameAr, 0, IsActive: false), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, retire.StatusCode);
        using var retiredType = await faisal.PostAsync($"api/estate/buildings/{b1.Id}/rooms", new SaveRoomRequest(floorId, $"V{suffix}5", vip.Code, 1), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, retiredType.StatusCode);
        var kept = (await faisal.SnapshotAsync(b1.Id)).Rooms.Single(r => r.Id == byCode.Id);
        Assert.Equal(vip.Code, kept.Type);                                    // existing rows keep the retired code

        // Deactivate the building (it has rooms, so DELETE keeps it for history): the demo estate's building list and
        // dashboard figures, asserted in ScopeAndPermissionTests, must see B1 and B2 only whatever the class order.
        using var deactivated = await admin.DeleteAsync($"api/estate/buildings/{b1.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
    }

    [Fact]
    public async Task Workers_validate_nationality_and_category_against_the_lists()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var employer = (await faisal.GetAsync<List<EmployerDto>>("api/employers"))[0];
        var suffix = Suffix();

        var ok = await (await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, $"SU{suffix}", "Setup Worker", "indian", $"4{suffix}1".PadRight(10, '0')[..10], null, null, null, "skilled"), Guid.NewGuid().ToString())).ReadAsync<WorkerDto>();
        Assert.Equal("Indian", ok.Nationality);
        Assert.Equal(WorkerCategory.Skilled, ok.Category);

        using var badNationality = await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, $"SV{suffix}", "Setup Worker", "Martian", $"4{suffix}2".PadRight(10, '0')[..10], null, null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, badNationality.StatusCode);
        Assert.Contains("Setup › Nationalities", (await badNationality.ReadProblemAsync()).Errors["Nationality"][0]);

        using var badCategory = await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, $"SW{suffix}", "Setup Worker", "Indian", $"4{suffix}3".PadRight(10, '0')[..10], null, null, null, "Astronaut"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, badCategory.StatusCode);
        Assert.True((await badCategory.ReadProblemAsync()).Errors.ContainsKey("Category"));
    }

    [Fact]
    public async Task Maintenance_requests_and_the_public_form_use_the_category_list()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var b1 = await faisal.BuildingAsync("B1");
        var snapshot = await faisal.SnapshotAsync(b1.Id);
        var room = snapshot.Rooms.First(r => !string.IsNullOrEmpty(r.QrToken));

        using var unknown = await faisal.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(b1.Id, room.Id, null, "Landscaping", MaintenancePriority.Low, "Grass too long", false, null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Contains("Setup › Maintenance request categories", (await unknown.ReadProblemAsync()).Errors["Category"][0]);

        var byName = await (await faisal.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(b1.Id, room.Id, null, "Air conditioning", MaintenancePriority.Low, "Setup test: AC filter", false, null), Guid.NewGuid().ToString())).ReadAsync<MaintenanceRequestDto>();
        Assert.Equal(MaintenanceCategory.HVAC, byName.Category);

        var anonymous = factory.CreateClient();
        var categories = await anonymous.GetAsync<List<LookupItemDto>>("api/public/maintenance-categories");
        Assert.Contains(categories, c => c.Code == MaintenanceCategory.Plumbing);
        Assert.All(categories, c => Assert.True(c.IsActive));

        using var badPublic = await anonymous.PostAsJsonAsync($"api/public/rooms/{room.QrToken}/issues",
            new PublicIssueRequest("Landscaping", "Grass too long near the door.", "Ahmed", null, null, false, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, badPublic.StatusCode);
    }

    [Fact]
    public async Task Asset_models_belong_to_a_manufacturer_and_assets_must_match_the_pair()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var b1 = await faisal.BuildingAsync("B1");
        var suffix = Suffix();

        using var orphanModel = await faisal.PostAsync("api/setup/lookups/AssetModel", new SaveLookupItemRequest($"M-{suffix}", $"M-{suffix}"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, orphanModel.StatusCode);

        var make = await CreateAsync(faisal, LookupKind.AssetManufacturer, new SaveLookupItemRequest($"Daikin {suffix}", $"Daikin {suffix}"));
        var model = await CreateAsync(faisal, LookupKind.AssetModel, new SaveLookupItemRequest($"FTX-{suffix}", $"FTX-{suffix}", ParentId: make.Id));
        Assert.Equal(make.Code, model.ParentCode);

        var admin = await factory.AsAsync(TestUsers.Admin);
        using var makeWithModels = await admin.DeleteAsync($"api/setup/lookups/AssetManufacturer/{make.Id}");
        Assert.Equal(HttpStatusCode.Conflict, makeWithModels.StatusCode);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        SaveAssetRequest Asset(string tag, string? maker, string? mdl) =>
            new(tag, "Split AC", AssetCategory.HVAC, b1.Id, null, null, Manufacturer: maker, Model: mdl, PurchaseDate: today);

        using var wrongPair = await faisal.PostAsync("api/assets", Asset($"AS-{suffix}-1", "Gree", model.Code), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, wrongPair.StatusCode);
        Assert.True((await wrongPair.ReadProblemAsync()).Errors.ContainsKey("Model"));
        using var modelWithoutMake = await faisal.PostAsync("api/assets", Asset($"AS-{suffix}-2", null, model.Code), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, modelWithoutMake.StatusCode);
        using var unknownMake = await faisal.PostAsync("api/assets", Asset($"AS-{suffix}-3", "Acme", null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, unknownMake.StatusCode);

        using var good = await faisal.PostAsync("api/assets", Asset($"AS-{suffix}-4", make.Code.ToLowerInvariant(), model.Code.ToLowerInvariant()), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, good.StatusCode);
        var asset = await good.ReadAsync<AssetDto>();
        Assert.Equal(make.Code, asset.Manufacturer);
        Assert.Equal(model.Code, asset.Model);

        // A model in use cannot move to another manufacturer, and cannot be deleted.
        var gree = (await faisal.GetAsync<List<LookupItemDto>>("api/setup/lookups/AssetManufacturer")).Single(x => x.Code == "Gree");
        using var move = await faisal.PutAsJsonAsync($"api/setup/lookups/AssetModel/{model.Id}", new SaveLookupItemRequest(model.Code, model.Name, ParentId: gree.Id), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, move.StatusCode);
        using var deleteUsed = await admin.DeleteAsync($"api/setup/lookups/AssetModel/{model.Id}");
        Assert.Equal(HttpStatusCode.Conflict, deleteUsed.StatusCode);
    }

    [Fact]
    public async Task Import_rejects_codes_that_are_not_in_the_lists()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var employer = (await faisal.GetAsync<List<EmployerDto>>("api/employers"))[0];
        var suffix = Suffix();
        string[] headers = ["Employee number", "Full name", "Employer code", "Nationality", "National ID", "Phone", "Expected check-out", "Building code", "Room number", "Bed code"];
        object?[][] rows =
        [
            [$"IM{suffix}1", "Import One", employer.Code, "Martian", $"5{suffix}1".PadRight(10, '0')[..10], null, null, null, null, null],
            [$"IM{suffix}2", "Import Two", employer.Code, "هندي", $"5{suffix}2".PadRight(10, '0')[..10], null, null, null, null, null]
        ];
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Workers");
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] is { } v) ws.Cell(r + 2, c + 1).Value = v.ToString();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);

        using var resp = await faisal.PostAsync("api/import/Workers", new Accommodation.Contracts.Import.ImportRequest("setup.xlsx", Convert.ToBase64String(ms.ToArray()), true), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var result = await resp.ReadAsync<Accommodation.Contracts.Import.ImportResult>();
        Assert.Equal(1, result.Errors);
        var error = result.Rows.Single(r => r.Status == Accommodation.Contracts.Import.ImportRowStatus.Error);
        Assert.Contains("Unknown nationality", error.Message);
        Assert.Contains("Setup › Nationalities", error.Message);
        Assert.DoesNotContain(result.Rows, r => r.Status == Accommodation.Contracts.Import.ImportRowStatus.Error && r.Message.Contains("هندي"));
    }
}
