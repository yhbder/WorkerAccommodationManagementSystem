using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class AssetTests(ApiFactory factory)
{
    private static string NewTag(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();

    private static async Task<(BuildingDto Building, RoomDto Room, RoomDto OtherRoom)> RoomsAsync(HttpClient http, string code)
    {
        var building = await http.BuildingAsync(code);
        var snapshot = await http.SnapshotAsync(building.Id);
        var rooms = snapshot.Rooms.OrderBy(r => r.Number).ToList();
        return (building, rooms[0], rooms[1]);
    }

    private static SaveAssetRequest Sample(string tag, Guid buildingId, Guid? roomId, DateOnly today) =>
        new(tag, "Split AC unit (test)", AssetCategory.HVAC, buildingId, roomId, null, AssetStatus.InService,
            "SN-TEST-1", "Gree", "GWC18", today.AddMonths(-6), 1850m, today.AddMonths(18), "Installed for the integration tests.");

    [Fact]
    public async Task Assets_are_registered_per_building_validated_and_scoped()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);                  // camp manager: Assets.Edit, all buildings
        var admin = await factory.AsAsync(TestUsers.Admin);
        var sami = await factory.AsAsync(TestUsers.Sami);                      // technician: Assets.View, B1 only
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var (b1, room, otherRoom) = await RoomsAsync(faisal, "B1");
        var (b2, roomB2, _) = await RoomsAsync(faisal, "B2");

        var tag = NewTag("TST-AC");
        using var created = await faisal.PostAsync("api/assets", Sample(tag, b1.Id, room.Id, today), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var asset = await created.ReadAsync<AssetDto>();
        Assert.Equal(tag, asset.Tag);
        Assert.Equal("B1", asset.BuildingCode);
        Assert.Equal(room.Number, asset.RoomNumber);
        Assert.Equal(AssetStatus.InService, asset.Status);
        Assert.True(asset.UnderWarranty);
        Assert.Equal(0, asset.TotalRequests);

        using var duplicate = await faisal.PostAsync("api/assets", Sample(tag, b1.Id, otherRoom.Id, today), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var noTag = await faisal.PostAsync("api/assets", Sample("", b1.Id, room.Id, today), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, noTag.StatusCode);
        Assert.Contains("Tag", (await noTag.ReadProblemAsync()).Errors.Keys);

        using var badWarranty = await faisal.PostAsync("api/assets", Sample(NewTag("TST"), b1.Id, room.Id, today) with { WarrantyEnd = today.AddYears(-2) }, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, badWarranty.StatusCode);
        Assert.Contains("WarrantyEnd", (await badWarranty.ReadProblemAsync()).Errors.Keys);

        using var wrongRoom = await faisal.PostAsync("api/assets", Sample(NewTag("TST"), b1.Id, roomB2.Id, today), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, wrongRoom.StatusCode);
        Assert.Contains("RoomId", (await wrongRoom.ReadProblemAsync()).Errors.Keys);

        // Listing: by room, by search, and the seeded register is there too.
        var inRoom = await faisal.GetAsync<PagedResult<AssetDto>>($"api/assets?roomId={room.Id}");
        Assert.Contains(inRoom.Items, a => a.Id == asset.Id);
        var searched = await faisal.GetAsync<PagedResult<AssetDto>>($"api/assets?search={tag}");
        Assert.Single(searched.Items);
        var seeded = await faisal.GetAsync<PagedResult<AssetDto>>("api/assets?buildingCode=B1&category=Safety");
        Assert.True(seeded.TotalCount >= 3, "the seeder registers a fire extinguisher per floor");
        Assert.All(seeded.Items, a => Assert.Equal(AssetCategory.Safety, a.Category));
        var disposedHidden = await faisal.GetAsync<PagedResult<AssetDto>>("api/assets?buildingCode=B1&search=B1-AC-OLD1");
        Assert.Empty(disposedHidden.Items);
        var disposedShown = await faisal.GetAsync<PagedResult<AssetDto>>("api/assets?buildingCode=B1&search=B1-AC-OLD1&includeDisposed=true");
        Assert.Equal(AssetStatus.Disposed, Assert.Single(disposedShown.Items).Status);

        // Update keeps the tag unique and applies the manual states.
        using var updated = await faisal.PutAsJsonAsync($"api/assets/{asset.Id}",
            Sample(tag, b1.Id, otherRoom.Id, today) with { Name = "Split AC unit (moved)", Status = AssetStatus.OutOfService }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var after = await updated.ReadAsync<AssetDto>();
        Assert.Equal("Split AC unit (moved)", after.Name);
        Assert.Equal(otherRoom.Number, after.RoomNumber);
        Assert.Equal(AssetStatus.OutOfService, after.Status);

        // Building scope: Sami sees B1 but neither B2's assets nor the B2 listing.
        var b2Tag = NewTag("TST-B2");
        var b2Asset = await (await faisal.PostAsync("api/assets", Sample(b2Tag, b2.Id, roomB2.Id, today), Guid.NewGuid().ToString())).ReadAsync<AssetDto>();
        var samiSees = await sami.GetAsync<AssetDetailDto>($"api/assets/{asset.Id}");
        Assert.Equal(asset.Id, samiSees.Asset.Id);
        using var samiB2 = await sami.GetAsync($"api/assets/{b2Asset.Id}");
        Assert.Equal(HttpStatusCode.NotFound, samiB2.StatusCode);
        using var samiB2List = await sami.GetAsync("api/assets?buildingCode=B2");
        Assert.Equal(HttpStatusCode.Forbidden, samiB2List.StatusCode);
        using var samiCreate = await sami.PostAsync("api/assets", Sample(NewTag("TST"), b1.Id, room.Id, today), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, samiCreate.StatusCode);                   // view only

        // Delete needs Assets.Delete (administrator) and an empty history.
        using var faisalDelete = await faisal.DeleteAsync($"api/assets/{asset.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, faisalDelete.StatusCode);
        using var deleted = await admin.DeleteAsync($"api/assets/{asset.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var gone = await faisal.GetAsync($"api/assets/{asset.Id}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        (await admin.DeleteAsync($"api/assets/{b2Asset.Id}")).Dispose();
    }

    [Fact]
    public async Task A_request_against_an_asset_holds_it_under_maintenance_until_the_request_closes()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var admin = await factory.AsAsync(TestUsers.Admin);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var (b1, room, otherRoom) = await RoomsAsync(faisal, "B1");
        var technicians = await faisal.GetAsync<List<LookupDto>>("api/maintenance/technicians");
        var ali = technicians.Single(t => t.Code == TestUsers.Ali.EmployeeNumber);

        var asset = await (await faisal.PostAsync("api/assets", Sample(NewTag("TST-WH"), b1.Id, room.Id, today), Guid.NewGuid().ToString())).ReadAsync<AssetDto>();

        // The asset must sit in the request's room.
        using var wrongRoom = await faisal.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(b1.Id, otherRoom.Id, null, MaintenanceCategory.HVAC, MaintenancePriority.Normal, "AC not cooling", false, null, asset.Id), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, wrongRoom.StatusCode);
        Assert.Contains("AssetId", (await wrongRoom.ReadProblemAsync()).Errors.Keys);

        // A request without a room takes the asset's room, and the asset goes under maintenance.
        using var created = await faisal.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(b1.Id, null, null, MaintenanceCategory.HVAC, MaintenancePriority.High, "AC compressor rattling and not cooling.", false, null, asset.Id), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var request = await created.ReadAsync<MaintenanceRequestDto>();
        Assert.Equal(asset.Id, request.AssetId);
        Assert.Equal(asset.Tag, request.AssetTag);
        Assert.Equal(room.Id, request.RoomId);
        Assert.Contains(request.Timeline, e => e.Text.Contains("Under maintenance"));

        var held = await faisal.GetAsync<AssetDetailDto>($"api/assets/{asset.Id}");
        Assert.Equal(AssetStatus.UnderMaintenance, held.Asset.Status);
        Assert.Equal(1, held.Asset.OpenRequests);
        Assert.Equal(request.Id, Assert.Single(held.Requests).Id);

        var filtered = await faisal.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?assetId={asset.Id}");
        Assert.Equal(request.Id, Assert.Single(filtered.Items).Id);

        // History blocks deletion.
        using var blocked = await admin.DeleteAsync($"api/assets/{asset.Id}");
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

        // The manual form cannot put it back in service while the request is open.
        using var forced = await faisal.PutAsJsonAsync($"api/assets/{asset.Id}", Sample(asset.Tag, b1.Id, room.Id, today) with { Status = AssetStatus.InService }, ApiTestClient.Json);
        Assert.Equal(AssetStatus.UnderMaintenance, (await forced.ReadAsync<AssetDto>()).Status);

        // Closing the request releases the asset and books the repair cost on it.
        foreach (var step in new ChangeMaintenanceStatusRequest[]
                 {
                     new(MaintenanceStatus.Assigned, ali.Id, null, null, null),
                     new(MaintenanceStatus.InProgress, null, null, null, null),
                     new(MaintenanceStatus.Completed, null, "Compressor mount replaced", 240.50m, null)
                 })
        {
            using var resp = await faisal.PostAsync($"api/maintenance/{request.Id}/status", step, Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            request = await resp.ReadAsync<MaintenanceRequestDto>();
        }
        Assert.Contains(request.Timeline, e => e.Text.Contains("back in service"));

        var released = await faisal.GetAsync<AssetDetailDto>($"api/assets/{asset.Id}");
        Assert.Equal(AssetStatus.InService, released.Asset.Status);
        Assert.Equal(0, released.Asset.OpenRequests);
        Assert.Equal(1, released.Asset.TotalRequests);
        Assert.Equal(240.50m, released.Asset.RepairCost);

        // A disposed asset takes no more requests.
        (await faisal.PutAsJsonAsync($"api/assets/{asset.Id}", Sample(asset.Tag, b1.Id, room.Id, today) with { Status = AssetStatus.Disposed }, ApiTestClient.Json)).Dispose();
        using var onDisposed = await faisal.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(b1.Id, room.Id, null, MaintenanceCategory.HVAC, MaintenancePriority.Normal, "Still rattling", false, null, asset.Id), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, onDisposed.StatusCode);
    }

    [Fact]
    public async Task Assets_report_lists_the_register_and_the_maintenance_report_costs_per_asset()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        using var all = await faisal.GetAsync("api/reports/assets?format=csv");
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        var csv = await all.Content.ReadAsStringAsync();
        Assert.Contains("B1-AC-101,", csv);                                   // seeded split AC in room 101
        Assert.Contains("B1-WH-F1,", csv);                                    // seeded water heater, ground floor
        Assert.Contains("Repair cost to date,", csv);
        Assert.DoesNotContain("B1-AC-OLD1", csv);                             // disposed assets stay out unless asked for

        using var disposed = await faisal.GetAsync("api/reports/assets?status=Disposed&format=csv");
        var rows = (await disposed.Content.ReadAsStringAsync()).Replace("\r", "").Split("\nAssets\n")[1].Split('\n').Skip(1).Where(l => l.Length > 0).ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Contains(",Disposed,", r));

        var sami = await factory.AsAsync(TestUsers.Sami);
        using var b2 = await sami.GetAsync("api/reports/assets?buildingCode=B2&format=csv");
        Assert.Equal(HttpStatusCode.Forbidden, b2.StatusCode);

        using var maintenance = await faisal.GetAsync("api/reports/maintenance?format=csv");
        var maintenanceCsv = (await maintenance.Content.ReadAsStringAsync()).Replace("\r", "");
        Assert.Contains("\nRepair cost by asset\n", maintenanceCsv);         // seeded HVAC / heater faults point at assets
    }
}
