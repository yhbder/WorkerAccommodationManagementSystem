using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Workers;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class WorkerAdminTests(ApiFactory factory)
{
    [Fact]
    public async Task Camp_manager_creates_a_worker_assigns_a_bed_and_releases_it()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);        // Camp Manager: Workers.Edit + ViewSensitive, all buildings
        var employers = await faisal.GetAsync<List<EmployerDto>>("api/employers");
        Assert.True(employers.Count >= 3, "the three demo employers are seeded; tests may add more");
        var employer = employers.First();
        var employee = $"WT{Guid.NewGuid():N}"[..12];

        using var created = await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, employee, "Test Worker", "Indian", "2123456789", "0551234567", null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var worker = await created.ReadAsync<WorkerDto>();
        Assert.Null(worker.BedId);
        Assert.False(worker.NationalIdMasked);
        Assert.Equal("2123456789", worker.NationalId);

        using var dup = await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, employee, "Dup", null, "2123456789", null, null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        // Assign to an available bed in B1: the bed becomes Occupied and names the worker.
        var b1 = await faisal.BuildingAsync("B1");
        var snapshot = await faisal.SnapshotAsync(b1.Id);
        var bed = snapshot.Beds.First(b => b.Status == BedStatus.Available);
        using var assigned = await faisal.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(bed.Id), Guid.NewGuid().ToString());
        var withBed = await assigned.ReadAsync<WorkerDto>();
        Assert.Equal(bed.Id, withBed.BedId);
        Assert.Equal("B1", withBed.BuildingCode);
        Assert.NotNull(withBed.CheckedInAt);

        var after = (await faisal.SnapshotAsync(b1.Id)).Beds.Single(b => b.Id == bed.Id);
        Assert.Equal(BedStatus.Occupied, after.Status);
        Assert.Equal(employee, after.WorkerEmployeeNumber);

        // An occupied bed cannot be given to someone else.
        var other = snapshot.Beds.First(b => b.Status == BedStatus.Occupied && b.WorkerId != worker.Id);
        using var taken = await faisal.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(other.Id), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);

        // Update master data keeps the bed; the list shows the worker in B1.
        using var updated = await faisal.PutAsJsonAsync($"api/workers/{worker.Id}",
            new SaveWorkerRequest(employer.Id, employee, "Test Worker Renamed", "Nepali", "2123456789", null, new DateOnly(2027, 1, 31)), ApiTestClient.Json);
        var renamed = await updated.ReadAsync<WorkerDto>();
        Assert.Equal("Test Worker Renamed", renamed.FullName);
        Assert.Equal(bed.Id, renamed.BedId);
        var listed = await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={employee}&buildingCode=B1");
        Assert.Single(listed.Items);

        // Release: bed Available again.
        using var released = await faisal.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(null), Guid.NewGuid().ToString());
        Assert.Null((await released.ReadAsync<WorkerDto>()).BedId);
        Assert.Equal(BedStatus.Available, (await faisal.SnapshotAsync(b1.Id)).Beds.Single(b => b.Id == bed.Id).Status);

        // Deactivate: gone from the active list.
        // Deactivate needs Workers.Delete, which the Camp Manager role does not hold; the administrator does.
        using var noDelete = await faisal.DeleteAsync($"api/workers/{worker.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, noDelete.StatusCode);
        var admin = await factory.AsAsync(TestUsers.Admin);
        using var deleted = await admin.DeleteAsync($"api/workers/{worker.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var afterDelete = await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={employee}");
        Assert.Empty(afterDelete.Items);
    }

    [Fact]
    public async Task Worker_writes_need_Workers_Edit_and_bed_moves_respect_building_scope()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);            // Inventory Clerk: Workers.View only
        var employers = await noor.GetAsync<List<EmployerDto>>("api/employers");
        using var forbidden = await noor.PostAsync("api/workers",
            new SaveWorkerRequest(employers[0].Id, "WX1", "No Rights", null, "2999999999", null, null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // Give a scoped user Workers.Edit for B1 only, then try to place a worker in B2.
        var admin = await factory.AsAsync(TestUsers.Admin);
        var roleName = $"B1-Housing-{Guid.NewGuid():N}"[..24];
        using var role = await admin.PostAsync("api/admin/roles",
            new Contracts.Admin.SaveRoleRequest(roleName, null, ["Workers.View", "Workers.Edit", "Inventory.View"]), Guid.NewGuid().ToString());
        role.EnsureSuccessStatusCode();
        var employee = $"H{Guid.NewGuid():N}"[..12];
        using var user = await admin.PostAsync("api/admin/users",
            new Contracts.Admin.CreateUserRequest(employee, $"{employee}@test.local", "Housing B1", null, "Housing-Pass-1", false, false, [roleName], ["B1"], null), Guid.NewGuid().ToString());
        user.EnsureSuccessStatusCode();

        var housing = factory.CreateClient();
        var login = await housing.LoginAsync(new TestUser(employee, "", "", "Housing-Pass-1", [], []));
        housing.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login.AccessToken);

        using var created = await housing.PostAsync("api/workers",
            new SaveWorkerRequest(employers[0].Id, $"WS{Guid.NewGuid():N}"[..12], "Scoped Worker", null, "2555555555", null, null), Guid.NewGuid().ToString());
        var worker = await created.ReadAsync<WorkerDto>();

        var b2 = await admin.BuildingAsync("B2");
        var bedInB2 = (await admin.SnapshotAsync(b2.Id)).Beds.First(b => b.Status == BedStatus.Available);
        using var outside = await housing.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(bedInB2.Id), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);

        var b1 = await housing.BuildingAsync("B1");
        var bedInB1 = (await housing.SnapshotAsync(b1.Id)).Beds.First(b => b.Status == BedStatus.Available);
        using var inside = await housing.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(bedInB1.Id), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);

        // Clean up so the estate figures other tests read stay close to the seed.
        using var release = await admin.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(null), Guid.NewGuid().ToString());
        release.EnsureSuccessStatusCode();
    }
}
