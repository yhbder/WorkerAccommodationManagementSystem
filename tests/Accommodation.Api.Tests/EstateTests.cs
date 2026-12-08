using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Workers;

namespace Accommodation.Api.Tests;

/// <summary>
/// Estate setup from the office: the hierarchy is created through the API with capacity enforced, beds added in
/// bulk, deletions refused when history exists, and free beds recommended by employer, category, shift and
/// "fill existing rooms first".
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class EstateTests(ApiFactory factory)
{
    private static string Suffix() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    [Fact]
    public async Task Hierarchy_is_created_with_capacity_enforced_and_bulk_beds()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);                  // Inventory.Edit, all buildings, not Delete
        var ali = await factory.AsAsync(TestUsers.Ali);                        // technician: Inventory.View only
        var suffix = Suffix();

        // Site and building need estate-wide access; Faisal has it, the technician has no Inventory.Edit at all.
        using var siteResp = await faisal.PostAsync("api/estate/sites", new SaveSiteRequest($"S{suffix}", "Estate test site", "Dammam"), Guid.NewGuid().ToString());
        var site = await siteResp.ReadAsync<SiteDetailDto>();
        Assert.Equal($"S{suffix}", site.Code);
        using var forbidden = await ali.PostAsync("api/estate/sites", new SaveSiteRequest("X", "x", null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var buildingResp = await faisal.PostAsync("api/estate/buildings", new SaveBuildingRequest(site.Id, $"E{suffix}", "Estate test building"), Guid.NewGuid().ToString());
        var building = (await buildingResp.ReadAsync<EstateBuildingDto>()).Building;
        Assert.Equal($"E{suffix}", building.Code);
        using var dupCode = await faisal.PostAsync("api/estate/buildings", new SaveBuildingRequest(site.Id, $"E{suffix}", "Again"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, dupCode.StatusCode);

        var ground = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/floors", new SaveFloorRequest(0, null), Guid.NewGuid().ToString())).ReadAsync<FloorDto>();
        Assert.Equal("Ground floor", ground.Name);
        var first = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/floors", new SaveFloorRequest(1, "First"), Guid.NewGuid().ToString())).ReadAsync<FloorDto>();

        var r1 = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/rooms", new SaveRoomRequest(ground.Id, "G01", RoomType.Standard, 2), Guid.NewGuid().ToString())).ReadAsync<RoomDto>();
        var r2 = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/rooms", new SaveRoomRequest(first.Id, "101", RoomType.Standard, 4), Guid.NewGuid().ToString())).ReadAsync<RoomDto>();
        using var badCapacity = await faisal.PostAsync($"api/estate/buildings/{building.Id}/rooms", new SaveRoomRequest(first.Id, "102", RoomType.Standard, 0), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, badCapacity.StatusCode);
        using var wrongFloor = await faisal.PostAsync($"api/estate/buildings/{(await faisal.BuildingAsync("B1")).Id}/rooms", new SaveRoomRequest(first.Id, "999", RoomType.Standard, 2), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, wrongFloor.StatusCode);

        // Single beds up to the capacity, then 409.
        var a = await (await faisal.PostAsync($"api/estate/rooms/{r1.Id}/beds", new SaveBedRequest("A"), Guid.NewGuid().ToString())).ReadAsync<BedDto>();
        Assert.Equal(BedStatus.Available, a.Status);
        await (await faisal.PostAsync($"api/estate/rooms/{r1.Id}/beds", new SaveBedRequest("B", BedStatus.OutOfService), Guid.NewGuid().ToString())).ReadAsync<BedDto>();
        using var full = await faisal.PostAsync($"api/estate/rooms/{r1.Id}/beds", new SaveBedRequest("C"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, full.StatusCode);
        using var occupiedStatus = await faisal.PostAsync($"api/estate/rooms/{r2.Id}/beds", new SaveBedRequest("A", BedStatus.Occupied), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, occupiedStatus.StatusCode);

        // Capacity cannot drop below the beds; it can grow.
        using var shrink = await faisal.PutAsJsonAsync($"api/estate/rooms/{r1.Id}", new SaveRoomRequest(ground.Id, "G01", RoomType.Standard, 1), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, shrink.StatusCode);
        using var grow = await faisal.PutAsJsonAsync($"api/estate/rooms/{r1.Id}", new SaveRoomRequest(ground.Id, "G01", RoomType.Supervisor, 3), ApiTestClient.Json);
        Assert.Equal(RoomType.Supervisor, (await grow.ReadAsync<RoomDto>()).Type);

        // Bulk: the whole building, continuing each room's pattern up to capacity (G01 has A, B of 3; 101 is empty of 4).
        var bulk = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/beds/bulk", new BulkBedsRequest(null, null, null), Guid.NewGuid().ToString())).ReadAsync<BulkBedsResult>();
        Assert.Equal(2, bulk.RoomsTouched);
        Assert.Equal(5, bulk.BedsCreated);
        var snapshot = await faisal.SnapshotAsync(building.Id);
        Assert.Equal(["A", "B", "C"], snapshot.Beds.Where(b => b.RoomId == r1.Id).Select(b => b.Code).OrderBy(c => c));
        Assert.Equal(["A", "B", "C", "D"], snapshot.Beds.Where(b => b.RoomId == r2.Id).Select(b => b.Code).OrderBy(c => c));
        var again = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/beds/bulk", new BulkBedsRequest(null, r2.Id, 2), Guid.NewGuid().ToString())).ReadAsync<BulkBedsResult>();
        Assert.Equal(0, again.BedsCreated);
        Assert.Contains(again.Skipped, s => s.Contains("at capacity"));

        // Numeric pattern on a fresh room.
        var r3 = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/rooms", new SaveRoomRequest(first.Id, "102", RoomType.Standard, 3), Guid.NewGuid().ToString())).ReadAsync<RoomDto>();
        await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/beds/bulk", new BulkBedsRequest(null, r3.Id, 2, NumericCodes: true), Guid.NewGuid().ToString())).ReadAsync<BulkBedsResult>();
        Assert.Equal(["1", "2"], (await faisal.SnapshotAsync(building.Id)).Beds.Where(b => b.RoomId == r3.Id).Select(b => b.Code).OrderBy(c => c));

        // The estate list shows the building (active) and the sites endpoint counts it.
        Assert.Contains(await faisal.GetAsync<List<EstateBuildingDto>>("api/estate/buildings"), b => b.Building.Id == building.Id && b.IsActive);
        Assert.Equal(1, (await faisal.GetAsync<List<SiteDetailDto>>("api/estate/sites")).Single(s => s.Id == site.Id).Buildings);

        // Deleting needs Inventory.Delete (admin): an unused bed goes, a used room or a site with buildings is refused,
        // a building with rooms is deactivated rather than deleted.
        using var noDelete = await faisal.DeleteAsync($"api/estate/beds/{a.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, noDelete.StatusCode);
        using var bedGone = await admin.DeleteAsync($"api/estate/beds/{a.Id}");
        Assert.Equal(HttpStatusCode.NoContent, bedGone.StatusCode);
        using var siteBusy = await admin.DeleteAsync($"api/estate/sites/{site.Id}");
        Assert.Equal(HttpStatusCode.Conflict, siteBusy.StatusCode);
        using var deactivated = await admin.DeleteAsync($"api/estate/buildings/{building.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
        Assert.False((await admin.GetAsync<List<EstateBuildingDto>>("api/estate/buildings")).Single(b => b.Building.Id == building.Id).IsActive);
        Assert.DoesNotContain(await admin.GetAsync<List<BuildingDto>>("api/buildings/mine"), b => b.Id == building.Id);
    }

    [Fact]
    public async Task Beds_with_occupants_or_history_cannot_be_deleted()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var b1 = await admin.BuildingAsync("B1");
        var snapshot = await admin.SnapshotAsync(b1.Id);
        var occupied = snapshot.Beds.First(b => b.Status == BedStatus.Occupied);
        using var refused = await admin.DeleteAsync($"api/estate/beds/{occupied.Id}");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Bed is in use", (await refused.ReadProblemAsync()).Title);

        var room = snapshot.Rooms.First(r => snapshot.Beds.Any(b => b.RoomId == r.Id && b.Status == BedStatus.Occupied));
        using var roomRefused = await admin.DeleteAsync($"api/estate/rooms/{room.Id}");
        Assert.Equal(HttpStatusCode.Conflict, roomRefused.StatusCode);

        // An occupied bed keeps its state through an edit; only its code may change.
        using var relabel = await admin.PutAsJsonAsync($"api/estate/beds/{occupied.Id}", new SaveBedRequest(occupied.Code, BedStatus.OutOfService), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, relabel.StatusCode);
        using var same = await admin.PutAsJsonAsync($"api/estate/beds/{occupied.Id}", new SaveBedRequest(occupied.Code, BedStatus.Occupied), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);                      // Occupied is never a requested state
    }

    [Fact]
    public async Task Recommendations_prefer_same_employer_category_shift_and_partly_filled_rooms()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var suffix = Suffix();
        var employers = await faisal.GetAsync<List<EmployerDto>>("api/employers");
        var alr = employers.Single(e => e.Code == "ALR");
        var glf = employers.Single(e => e.Code == "GLF");

        // A private building: room 1 holds an ALR night-shift driver, room 2 a GLF day labourer, room 3 is empty.
        var site = await (await faisal.PostAsync("api/estate/sites", new SaveSiteRequest($"R{suffix}", "Reco site", null), Guid.NewGuid().ToString())).ReadAsync<SiteDetailDto>();
        var building = (await (await faisal.PostAsync("api/estate/buildings", new SaveBuildingRequest(site.Id, $"R{suffix}", "Reco building"), Guid.NewGuid().ToString())).ReadAsync<EstateBuildingDto>()).Building;
        var floor = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/floors", new SaveFloorRequest(1, null), Guid.NewGuid().ToString())).ReadAsync<FloorDto>();
        var rooms = new List<RoomDto>();
        foreach (var n in new[] { "1", "2", "3" })
            rooms.Add(await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/rooms", new SaveRoomRequest(floor.Id, n, RoomType.Standard, 2), Guid.NewGuid().ToString())).ReadAsync<RoomDto>());
        await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/beds/bulk", new BulkBedsRequest(null, null, null), Guid.NewGuid().ToString())).ReadAsync<BulkBedsResult>();
        var beds = (await faisal.SnapshotAsync(building.Id)).Beds;

        async Task<WorkerDto> HouseAsync(Guid employerId, WorkerCategory category, WorkShift shift, Guid bedId)
        {
            var number = $"RC{Guid.NewGuid():N}"[..12];
            var w = await (await faisal.PostAsync("api/workers", new SaveWorkerRequest(employerId, number, $"Reco {number}", null, $"27{Random.Shared.NextInt64(10_000_000, 99_999_999)}", null, null, null, category, shift), Guid.NewGuid().ToString())).ReadAsync<WorkerDto>();
            using var moved = await faisal.PostAsync($"api/workers/{w.Id}/bed", new AssignBedRequest(bedId), Guid.NewGuid().ToString());
            Assert.True(moved.IsSuccessStatusCode, await moved.Content.ReadAsStringAsync());
            return w;
        }
        await HouseAsync(alr.Id, WorkerCategory.Driver, WorkShift.Night, beds.First(b => b.RoomId == rooms[0].Id).Id);
        await HouseAsync(glf.Id, WorkerCategory.Labour, WorkShift.Day, beds.First(b => b.RoomId == rooms[1].Id).Id);

        // A new ALR night driver: room 1 first (same employer, category, shift, partly filled), then the empty room 3, and room 2 last (other employer, other shift).
        var candidate = await (await faisal.PostAsync("api/workers", new SaveWorkerRequest(alr.Id, $"RC{suffix}", "Reco Candidate", null, $"28{Random.Shared.NextInt64(10_000_000, 99_999_999)}", null, null, null, WorkerCategory.Driver, WorkShift.Night), Guid.NewGuid().ToString())).ReadAsync<WorkerDto>();
        Assert.Equal(WorkerCategory.Driver, candidate.Category);
        var ranked = await faisal.GetAsync<List<BedRecommendationDto>>($"api/beds/recommend?workerId={candidate.Id}&buildingId={building.Id}");
        Assert.Equal(4, ranked.Count);                                                  // 1 free in room 1, 1 in room 2, 2 in room 3
        Assert.Equal("1", ranked[0].RoomNumber);
        Assert.Equal(1, ranked[0].SameEmployerInRoom);
        Assert.Contains(ranked[0].Reasons, r => r.Code == "SameEmployer" && r.Count == 1 && r.Text == "Al Rajhi Contracting");
        Assert.Contains(ranked[0].Reasons, r => r.Code == "PartlyFilled");
        Assert.Equal("3", ranked[1].RoomNumber);
        Assert.Equal("2", ranked[^1].RoomNumber);
        Assert.True(ranked[^1].Score < ranked[1].Score);

        // Estate-wide the same bed still tops the list, and the room's reservation for the worker would outrank everything.
        var all = await faisal.GetAsync<List<BedRecommendationDto>>($"api/beds/recommend?workerId={candidate.Id}");
        Assert.Equal(ranked[0].BedId, all[0].BedId);
    }
}
