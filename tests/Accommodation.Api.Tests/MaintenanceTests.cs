using System.Net;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class MaintenanceTests(ApiFactory factory)
{
    private static async Task<(BuildingDto building, RoomDto room, BedDto bed)> AvailableBedAsync(HttpClient http, string code)
    {
        var building = await http.BuildingAsync(code);
        var snap = await http.SnapshotAsync(building.Id);
        var bed = snap.Beds.First(b => b.Status == BedStatus.Available);
        return (building, snap.Rooms.Single(r => r.Id == bed.RoomId), bed);
    }

    private static async Task<BedStatus> BedStatusAsync(HttpClient http, Guid buildingId, Guid bedId) =>
        (await http.SnapshotAsync(buildingId)).Beds.Single(b => b.Id == bedId).Status;

    [Fact]
    public async Task Seeded_list_supports_the_mobile_filters()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var all = await ali.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?{new MaintenanceFilter { Take = 50 }.ToQuery()}");
        Assert.True(all.TotalCount >= 10);

        var open = await ali.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?{new MaintenanceFilter { Status = MaintenanceStatus.New }.ToQuery()}");
        Assert.All(open.Items, i => Assert.Equal(MaintenanceStatus.New, i.Status));

        var overdue = await ali.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?{new MaintenanceFilter { Overdue = true }.ToQuery()}");
        Assert.All(overdue.Items, i => Assert.True(i.IsOverdue));

        var sorted = await ali.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?{new MaintenanceFilter { SortBy = "dueAt", Take = 50 }.ToQuery()}");
        var dues = sorted.Items.Select(i => i.DueAt).ToList();
        Assert.Equal(dues.OrderBy(d => d).ToList(), dues);

        var techs = await ali.GetAsync<List<LookupDto>>("api/maintenance/technicians");
        Assert.Contains(techs, t => t.Code == TestUsers.Ali.EmployeeNumber);
        Assert.DoesNotContain(techs, t => t.Code == TestUsers.Noor.EmployeeNumber);
    }

    [Fact]
    public async Task Create_is_idempotent_and_flags_the_bed_under_maintenance()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var (building, room, bed) = await AvailableBedAsync(ali, "B2");
        var marker = $"idempotency test {Guid.NewGuid():N}";
        var body = new CreateMaintenanceRequest(building.Id, room.Id, bed.Id, MaintenanceCategory.Furniture, MaintenancePriority.High, marker, true, null);
        var key = Guid.NewGuid().ToString();

        using var first = await ali.PostAsync("api/maintenance", body, key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var created = await first.ReadAsync<MaintenanceRequestDto>();
        Assert.StartsWith("MR-", created.Number);
        Assert.Equal(MaintenanceStatus.New, created.Status);
        Assert.NotNull(created.DueAt);
        Assert.Single(created.Timeline.Where(e => e.Status == MaintenanceStatus.New));

        using var replay = await ali.PostAsync("api/maintenance", body, key);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(created.Id, (await replay.ReadAsync<MaintenanceRequestDto>()).Id);

        var found = await ali.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?{new MaintenanceFilter { Search = marker }.ToQuery()}");
        Assert.Equal(1, found.TotalCount);

        Assert.Equal(BedStatus.UnderMaintenance, await BedStatusAsync(ali, building.Id, bed.Id));
    }

    [Fact]
    public async Task Status_transitions_follow_the_workflow_and_release_the_bed_on_completion()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var aliId = Guid.Parse((await ali.GetAsync<Contracts.Auth.UserProfileDto>("api/me")).Id);
        var (building, room, bed) = await AvailableBedAsync(ali, "B1");
        using var createResp = await ali.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(building.Id, room.Id, bed.Id, MaintenanceCategory.Plumbing, MaintenancePriority.Normal, "workflow test", true, null), Guid.NewGuid().ToString());
        var mr = await createResp.ReadAsync<MaintenanceRequestDto>();
        var url = $"api/maintenance/{mr.Id}/status";

        using var noTech = await ali.PostAsync(url, new ChangeMaintenanceStatusRequest(MaintenanceStatus.Assigned, null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, noTech.StatusCode);
        Assert.Contains("TechnicianId", (await noTech.ReadProblemAsync()).Errors.Keys);

        using var skip = await ali.PostAsync(url, new ChangeMaintenanceStatusRequest(MaintenanceStatus.Completed, null, null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, skip.StatusCode);
        Assert.Equal("Invalid status transition", (await skip.ReadProblemAsync()).Title);

        using var assign = await ali.PostAsync(url, new ChangeMaintenanceStatusRequest(MaintenanceStatus.Assigned, aliId, null, null, null), Guid.NewGuid().ToString());
        var assigned = await assign.ReadAsync<MaintenanceRequestDto>();
        Assert.Equal(MaintenanceStatus.Assigned, assigned.Status);
        Assert.Equal("Ali Hassan", assigned.TechnicianName);

        using var start = await ali.PostAsync(url, new ChangeMaintenanceStatusRequest(MaintenanceStatus.InProgress, null, "On site", null, null));
        Assert.Equal(MaintenanceStatus.InProgress, (await start.ReadAsync<MaintenanceRequestDto>()).Status);

        using var complete = await ali.PostAsync(url, new ChangeMaintenanceStatusRequest(MaintenanceStatus.Completed, null, "Fixed", 120.5m, null));
        var done = await complete.ReadAsync<MaintenanceRequestDto>();
        Assert.Equal(MaintenanceStatus.Completed, done.Status);
        Assert.Equal(120.5m, done.Cost);
        Assert.Contains(done.Timeline, e => e.Text == "Fixed");
        Assert.Equal(BedStatus.Available, await BedStatusAsync(ali, building.Id, bed.Id));

        using var closed = await ali.PostAsync(url, new ChangeMaintenanceStatusRequest(MaintenanceStatus.OnHold, null, null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        Assert.Equal("Request is closed", (await closed.ReadProblemAsync()).Title);
    }

    [Fact]
    public async Task Validation_errors_are_problem_details_with_field_names()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var b1 = await ali.BuildingAsync("B1");
        var b2 = await ali.BuildingAsync("B2");
        var roomInB2 = (await ali.SnapshotAsync(b2.Id)).Rooms.First();

        using var empty = await ali.PostAsync("api/maintenance", new CreateMaintenanceRequest(b1.Id, null, null, MaintenanceCategory.Other, MaintenancePriority.Low, "   ", false, null));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Contains("Description", (await empty.ReadProblemAsync()).Errors.Keys);

        using var wrongRoom = await ali.PostAsync("api/maintenance", new CreateMaintenanceRequest(b1.Id, roomInB2.Id, null, MaintenanceCategory.Other, MaintenancePriority.Low, "room of another building", false, null));
        Assert.Equal(HttpStatusCode.BadRequest, wrongRoom.StatusCode);
        Assert.Contains("RoomId", (await wrongRoom.ReadProblemAsync()).Errors.Keys);
    }

    [Fact]
    public async Task Out_of_scope_requests_are_invisible_to_read_and_forbidden_to_change()
    {
        var sami = await factory.AsAsync(TestUsers.Sami);              // B1 only
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var b2Request = (await faisal.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?{new MaintenanceFilter { BuildingCode = "B2" }.ToQuery()}")).Items.First();

        using var detail = await sami.GetAsync($"api/maintenance/{b2Request.Id}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);

        using var change = await sami.PostAsync($"api/maintenance/{b2Request.Id}/status", new ChangeMaintenanceStatusRequest(MaintenanceStatus.OnHold, null, null, null, null));
        Assert.Equal(HttpStatusCode.Forbidden, change.StatusCode);
    }

    [Fact]
    public async Task Timeline_entries_carry_the_code_and_arguments_the_office_app_localises()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var b1 = await faisal.BuildingAsync("B1");
        var created = await (await faisal.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(b1.Id, null, null, MaintenanceCategory.Electrical, MaintenancePriority.Normal, "Corridor light flickering (timeline code test).", false, null), Guid.NewGuid().ToString()))
            .ReadAsync<MaintenanceRequestDto>();
        var opened = Assert.Single(created.Timeline);
        Assert.Equal("Created", opened.Code);
        Assert.Equal("Request created", opened.Text);

        // Without a note the status change is a coded entry; the English text stays as the fallback for e-mails and old clients.
        var started = await (await faisal.PostAsync($"api/maintenance/{created.Id}/status",
            new ChangeMaintenanceStatusRequest(MaintenanceStatus.InProgress, null, null, null, null), Guid.NewGuid().ToString())).ReadAsync<MaintenanceRequestDto>();
        var change = started.Timeline.Last();
        Assert.Equal("StatusChanged", change.Code);
        Assert.Equal("@MaintenanceStatus.InProgress", Assert.Single(change.Args!));
        Assert.Equal("Status changed to in progress", change.Text);

        // A note is the user's own words: no code, shown as written.
        var held = await (await faisal.PostAsync($"api/maintenance/{created.Id}/status",
            new ChangeMaintenanceStatusRequest(MaintenanceStatus.OnHold, null, "Waiting for the spare part", null, null), Guid.NewGuid().ToString())).ReadAsync<MaintenanceRequestDto>();
        var note = held.Timeline.Last();
        Assert.Null(note.Code);
        Assert.Equal("Waiting for the spare part", note.Text);
    }
}
