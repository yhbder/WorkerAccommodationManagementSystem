using System.Net;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Dashboard;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Workers;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class ScopeAndPermissionTests(ApiFactory factory)
{
    [Fact]
    public async Task Buildings_mine_is_filtered_by_the_building_claims()
    {
        var sami = await factory.AsAsync(TestUsers.Sami);
        var mine = await sami.GetAsync<List<BuildingDto>>("api/buildings/mine");
        Assert.Equal(["B1"], mine.Select(b => b.Code).ToArray());
        Assert.Equal(40, mine[0].TotalBeds);

        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var all = await faisal.GetAsync<List<BuildingDto>>("api/buildings/mine");
        Assert.Equal(["B1", "B2"], all.Select(b => b.Code).ToArray());
    }

    [Fact]
    public async Task Out_of_scope_building_is_a_403_problem_with_a_readable_title()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var b2 = await faisal.BuildingAsync("B2");

        var sami = await factory.AsAsync(TestUsers.Sami);
        using var dashboard = await sami.GetAsync("api/dashboard/summary?buildingCode=B2");
        Assert.Equal(HttpStatusCode.Forbidden, dashboard.StatusCode);
        Assert.Equal("Building outside your scope", (await dashboard.ReadProblemAsync()).Title);

        using var snapshot = await sami.GetAsync($"api/inventory/buildings/{b2.Id}/snapshot");
        Assert.Equal(HttpStatusCode.Forbidden, snapshot.StatusCode);

        using var maintenance = await sami.GetAsync("api/maintenance?buildingCode=B2&skip=0&take=10");
        Assert.Equal(HttpStatusCode.Forbidden, maintenance.StatusCode);
    }

    [Fact]
    public async Task Missing_permission_is_a_403_problem()
    {
        var sami = await factory.AsAsync(TestUsers.Sami);          // Technician: no Workers.View
        using var workers = await sami.GetAsync("api/workers");
        Assert.Equal(HttpStatusCode.Forbidden, workers.StatusCode);
        Assert.Equal("application/problem+json", workers.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task National_id_is_masked_unless_the_caller_may_view_sensitive_data()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);           // Workers.View without ViewSensitive
        var masked = await noor.GetAsync<PagedResult<WorkerDto>>("api/workers?take=5");
        Assert.NotEmpty(masked.Items);
        Assert.All(masked.Items, w => { Assert.True(w.NationalIdMasked); Assert.StartsWith("******", w.NationalId); });

        var faisal = await factory.AsAsync(TestUsers.Faisal);       // Camp Manager has Workers.ViewSensitive
        var clear = await faisal.GetAsync<PagedResult<WorkerDto>>("api/workers?take=5");
        Assert.All(clear.Items, w => { Assert.False(w.NationalIdMasked); Assert.DoesNotContain("*", w.NationalId); });
    }

    [Fact]
    public async Task Dashboard_operational_capacity_excludes_maintenance_and_out_of_service_beds()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var dash = await faisal.GetAsync<DashboardSummaryDto>("api/dashboard/summary");
        Assert.Equal(2, dash.TotalBuildings);
        Assert.Equal(80, dash.TotalBeds);
        var outOfService = (await faisal.GetAsync<List<BuildingDto>>("api/buildings/mine")).Sum(b => b.OutOfServiceBeds);
        Assert.Equal(dash.TotalBeds - dash.BedsUnderMaintenance - outOfService, dash.OperationalCapacity);
        Assert.Equal(dash.ContractedBeds - dash.OccupiedBeds, dash.ContractualGap);
        Assert.True(dash.OpenMaintenanceRequests >= dash.OverdueMaintenanceRequests);
    }

    [Fact]
    public async Task Room_qr_token_resolves_inside_scope_and_is_404_when_unknown()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var b1 = await ali.BuildingAsync("B1");
        var snap = await ali.SnapshotAsync(b1.Id);
        var room = snap.Rooms.First();

        var resolved = await ali.GetAsync<Contracts.Maintenance.RoomQrResolutionDto>($"api/rooms/by-qr/{Uri.EscapeDataString(room.QrToken!)}");
        Assert.Equal(room.Id, resolved.RoomId);
        Assert.Equal("B1", resolved.BuildingCode);

        using var unknown = await ali.GetAsync("api/rooms/by-qr/NOPE");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
