using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.AccessControl;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Settings;
using Accommodation.Contracts.Workers;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

/// <summary>
/// The API-mode tests share one stub platform and one settings row, so they run one at a time (the xUnit
/// collection already serialises the class) and each puts the mode back the way it found it.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AccessControlTests(ApiFactory factory)
{
    private StubAccessControlProvider Stub => factory.Services.GetRequiredService<StubAccessControlProvider>();

    private Task<(int Confirmed, int Expired, int? Reconciled)> RunAsync(bool daily = false) =>
        factory.Services.GetRequiredService<AccessControlDispatcher>().RunOnceAsync(CancellationToken.None, forceDaily: daily);

    private static async Task SetModeAsync(HttpClient admin, AccessControlMode mode)
    {
        var s = await admin.GetAsync<SystemSettingsDto>("api/settings");
        using var resp = await admin.PutAsJsonAsync("api/settings", new SaveSystemSettingsRequest(s.ApproveReservations, s.ApproveCheckIns, s.ApproveTransfers, s.ApproveCheckOuts, s.ApproveMoveOuts,
            s.ReservationExpiryHours, s.OverContractPolicy, s.ContractExpiryWarningDays, mode, mode == AccessControlMode.Api ? "https://stub.local/api" : null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    private static async Task<List<AccessCommandDto>> CommandsOfAsync(HttpClient http, Guid workerId, Guid? movementId = null) =>
        (await http.GetAsync<PagedResult<AccessCommandDto>>($"api/access-control/commands?workerId={workerId}&take=50")).Items
            .Where(c => movementId is null || c.MovementId == movementId).ToList();

    private static async Task<(WorkerDto Worker, BedDto B1Bed, BedDto B2Bed)> FreshWorkerAndBedsAsync(HttpClient http, bool fresh = false)
    {
        var worker = await http.UnhousedWorkerAsync(fresh: fresh);
        var b1 = await http.SnapshotAsync((await http.BuildingAsync("B1")).Id);
        var b2 = await http.SnapshotAsync((await http.BuildingAsync("B2")).Id);
        return (worker, b1.Beds.Last(b => b.Status == BedStatus.Available), b2.Beds.Last(b => b.Status == BedStatus.Available));
    }

    private static async Task<MovementDto> MoveAsync(HttpClient http, MovementType type, Guid workerId, Guid? bedId)
    {
        using var resp = await http.PostAsync("api/movements", new RequestMovementRequest(type, workerId, bedId, "access-control test", null, null), Guid.NewGuid().ToString());
        Assert.True(resp.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, $"{type} -> {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        return await resp.ReadAsync<MovementDto>();
    }

    [Fact]
    public async Task Movements_queue_grants_and_revokes_that_the_platform_receives()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        await SetModeAsync(admin, AccessControlMode.Api);
        Stub.Reset();
        try
        {
            var (worker, b1Bed, b2Bed) = await FreshWorkerAndBedsAsync(faisal);

            var checkIn = await MoveAsync(faisal, MovementType.CheckIn, worker.Id, b1Bed.Id);
            Assert.Equal(MovementStatus.Executed, checkIn.Status);
            var afterCheckIn = await CommandsOfAsync(faisal, worker.Id, checkIn.Id);
            var grant = Assert.Single(afterCheckIn);
            Assert.Equal(AccessCommandType.Grant, grant.Type);
            Assert.Equal(AccessCommandStatus.Pending, grant.Status);
            Assert.Equal(AccessCommandTrigger.CheckIn, grant.Trigger);
            Assert.Equal("ACC-B1", grant.GroupCode);
            Assert.Equal(checkIn.Number, grant.MovementNumber);

            var (confirmed, _, _) = await RunAsync();
            Assert.True(confirmed >= 1);
            Assert.Equal(AccessCommandStatus.Confirmed, (await CommandsOfAsync(faisal, worker.Id, checkIn.Id)).Single().Status);
            Assert.Contains(Stub.Calls, c => c.Operation == "Grant" && c.Request.EmployeeNumber == worker.EmployeeNumber && c.Request.GroupCode == "ACC-B1" && c.Request.CommandId == grant.Id);
            Assert.True(Stub.Has(worker.EmployeeNumber, "ACC-B1"));

            // Transfer to the other building: revoke old, grant new.
            var transfer = await MoveAsync(faisal, MovementType.Transfer, worker.Id, b2Bed.Id);
            var afterTransfer = await CommandsOfAsync(faisal, worker.Id, transfer.Id);
            Assert.Contains(afterTransfer, c => c.Type == AccessCommandType.Revoke && c.GroupCode == "ACC-B1");
            Assert.Contains(afterTransfer, c => c.Type == AccessCommandType.Grant && c.GroupCode == "ACC-B2");
            await RunAsync();
            Assert.False(Stub.Has(worker.EmployeeNumber, "ACC-B1"));
            Assert.True(Stub.Has(worker.EmployeeNumber, "ACC-B2"));

            // Check-out: revoke.
            await MoveAsync(faisal, MovementType.CheckOut, worker.Id, null);
            await RunAsync();
            Assert.Contains(await CommandsOfAsync(faisal, worker.Id), c => c.Type == AccessCommandType.Revoke && c.Trigger == AccessCommandTrigger.CheckOut && c.Status == AccessCommandStatus.Confirmed);
            Assert.False(Stub.Has(worker.EmployeeNumber, "ACC-B2"));

            // Technicians have no access-control permission.
            var sami = await factory.AsAsync(TestUsers.Sami);
            using var denied = await sami.GetAsync("api/access-control/commands");
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        finally
        {
            await SetModeAsync(admin, AccessControlMode.Manual);
        }
    }

    [Fact]
    public async Task Failed_sends_back_off_and_can_be_retried_or_completed_by_hand()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        await SetModeAsync(admin, AccessControlMode.Api);
        Stub.Reset();
        try
        {
            await RunAsync(daily: true);                                            // a clean daily pass first, so only this test's command fails
            // A brand-new worker: a pool worker may still carry a pending grant from an earlier test, which would deduplicate this one.
            var (worker, b1Bed, _) = await FreshWorkerAndBedsAsync(faisal, fresh: true);
            var checkIn = await MoveAsync(faisal, MovementType.CheckIn, worker.Id, b1Bed.Id);
            Assert.Equal(MovementStatus.Executed, checkIn.Status);
            var grant = (await CommandsOfAsync(faisal, worker.Id, checkIn.Id)).Single();

            Stub.FailWith = "platform offline";
            await RunAsync();
            var failed = (await CommandsOfAsync(faisal, worker.Id, checkIn.Id)).Single();
            Assert.Equal(AccessCommandStatus.Pending, failed.Status);                 // still queued: retries are automatic
            Assert.Equal(1, failed.Attempts);
            Assert.Contains("platform offline", failed.LastError);
            Assert.True(failed.NextAttemptAt > DateTimeOffset.UtcNow.AddSeconds(30));  // backed off
            await RunAsync();
            Assert.Equal(1, (await CommandsOfAsync(faisal, worker.Id, checkIn.Id)).Single().Attempts);   // not due yet

            // The office retries by hand once the platform is back.
            Stub.FailWith = null;
            using var retry = await faisal.PostAsync($"api/access-control/commands/{grant.Id}/retry", new { });
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
            await RunAsync();
            Assert.Equal(AccessCommandStatus.Confirmed, (await CommandsOfAsync(faisal, worker.Id, checkIn.Id)).Single().Status);

            // Check out while the platform is down again, then confirm the revoke was done at the desk.
            var checkOut = await MoveAsync(faisal, MovementType.CheckOut, worker.Id, null);
            var revoke = (await CommandsOfAsync(faisal, worker.Id, checkOut.Id)).Single();
            using var done = await faisal.PostAsync($"api/access-control/commands/{revoke.Id}/complete", new CompleteAccessCommandRequest("Card collected at the gate"));
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
            var completed = await done.ReadAsync<AccessCommandDto>();
            Assert.Equal(AccessCommandStatus.ManuallyCompleted, completed.Status);
            Assert.Equal(TestUsers.Faisal.FullName, completed.CompletedByName);
            Assert.Equal("Card collected at the gate", completed.CompletionNote);
            using var again = await faisal.PostAsync($"api/access-control/commands/{revoke.Id}/complete", new CompleteAccessCommandRequest(null));
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        }
        finally
        {
            await SetModeAsync(admin, AccessControlMode.Manual);
        }
    }

    [Fact]
    public async Task Manual_mode_leaves_commands_pending_and_the_daily_report_lists_them()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var (worker, b1Bed, _) = await FreshWorkerAndBedsAsync(faisal);
        var checkIn = await MoveAsync(faisal, MovementType.CheckIn, worker.Id, b1Bed.Id);
        var callsBefore = Stub.Calls.Count;
        await RunAsync();
        var grant = (await CommandsOfAsync(faisal, worker.Id, checkIn.Id)).Single();
        Assert.Equal(AccessCommandStatus.Pending, grant.Status);
        Assert.Equal(callsBefore, Stub.Calls.Count);

        var summary = await faisal.GetAsync<AccessControlSummaryDto>("api/access-control/summary");
        Assert.Equal(AccessControlMode.Manual, summary.Mode);
        Assert.False(summary.ProviderAvailable);
        Assert.True(summary.Pending >= 1);

        using var report = await faisal.GetAsync("api/reports/access-control-daily?format=csv");
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        var csv = (await report.Content.ReadAsStringAsync()).Replace("\r", "");
        Assert.Contains("\nGrants\n", csv);
        Assert.Contains("\nRevokes\n", csv);
        Assert.Contains($"B1,ACC-B1,{worker.EmployeeNumber},", csv);
        Assert.Contains(",Pending,", csv);

        using var openOnly = await faisal.GetAsync("api/reports/access-control-daily?openOnly=true&buildingCode=B2&format=csv");
        Assert.DoesNotContain(worker.EmployeeNumber, await openOnly.Content.ReadAsStringAsync());

        await MoveAsync(faisal, MovementType.CheckOut, worker.Id, null);                // give the bed back
    }

    [Fact]
    public async Task Reconciliation_corrects_what_the_platform_has()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        await SetModeAsync(admin, AccessControlMode.Api);
        Stub.Reset();
        try
        {
            // The first pass grants every occupant the platform lacks (the stub starts empty) and flushes leftovers.
            var (_, _, initial) = await RunAsync(daily: true);
            Assert.True(initial > 0, "the empty platform should receive a grant per occupant");
            // Now the platform still lists a worker who holds no bed.
            var employer = (await faisal.GetAsync<List<EmployerDto>>("api/employers")).First();
            var ghostNumber = $"GH{Guid.NewGuid():N}"[..12].ToUpperInvariant();
            var ghost = await (await faisal.PostAsync("api/workers", new SaveWorkerRequest(employer.Id, ghostNumber, $"Ghost {ghostNumber}", null, $"21{Random.Shared.NextInt64(10_000_000, 99_999_999)}", null, null), Guid.NewGuid().ToString())).ReadAsync<WorkerDto>();
            var housed = (await faisal.GetAsync<PagedResult<WorkerDto>>("api/workers?buildingCode=B1&take=5")).Items.First();
            Stub.Seed(ghost.EmployeeNumber, "ACC-B1");

            var (_, _, reconciled) = await RunAsync(daily: true);
            Assert.Equal(1, reconciled);                                             // only the ghost's revoke is new
            var ghostRevoke = (await CommandsOfAsync(faisal, ghost.Id)).Single(c => c.Trigger == AccessCommandTrigger.Reconciliation);
            Assert.Equal(AccessCommandType.Revoke, ghostRevoke.Type);
            Assert.Equal(AccessCommandStatus.Confirmed, ghostRevoke.Status);          // applied in the same pass
            Assert.Contains(await CommandsOfAsync(faisal, housed.Id), c => c.Trigger == AccessCommandTrigger.Reconciliation && c.Type == AccessCommandType.Grant && c.GroupCode == "ACC-B1" && c.Status == AccessCommandStatus.Confirmed);
            Assert.False(Stub.Has(ghost.EmployeeNumber, "ACC-B1"));                // the dispatch pass after reconciliation applied them
            Assert.True(Stub.Has(housed.EmployeeNumber, "ACC-B1"));

            // Running the daily pass again raises nothing new.
            var (_, _, again) = await RunAsync(daily: true);
            Assert.Equal(0, again);
        }
        finally
        {
            await SetModeAsync(admin, AccessControlMode.Manual);
        }
    }

    [Fact]
    public async Task Groups_are_managed_per_building()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var groups = await faisal.GetAsync<List<AccessGroupDto>>("api/access-control/groups");
        Assert.Contains(groups, g => g.Code == "ACC-B1" && g.BuildingCode == "B1" && !g.IsRestricted);
        Assert.Contains(groups, g => g.Code == "ACC-PLANT" && g.IsRestricted && g.BuildingId is null);

        var b1 = await faisal.BuildingAsync("B1");
        using var created = await faisal.PostAsync("api/access-control/groups", new SaveAccessGroupRequest("acc-b1-gym", "B1 gym (restricted)", b1.Id, true), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var gym = await created.ReadAsync<AccessGroupDto>();
        Assert.Equal("ACC-B1-GYM", gym.Code);
        using var duplicate = await faisal.PostAsync("api/access-control/groups", new SaveAccessGroupRequest("ACC-B1-GYM", "again", b1.Id, true), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var updated = await faisal.PutAsJsonAsync($"api/access-control/groups/{gym.Id}", new SaveAccessGroupRequest("ACC-B1-GYM", "B1 gym", b1.Id, true, false, "ext-42"), ApiTestClient.Json);
        var after = await updated.ReadAsync<AccessGroupDto>();
        Assert.False(after.IsActive);
        Assert.Equal("ext-42", after.ExternalId);
    }

    [Fact]
    public async Task A_cancelled_command_is_not_counted_as_completed_today()
    {
        // Commands are only queued while the platform mode is Api; another test may have left it at Manual.
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        await SetModeAsync(admin, AccessControlMode.Api);
        Stub.Reset();
        try
        {
            // A brand-new worker: a pool worker may still carry a pending grant from an earlier test, which would deduplicate this one.
            var (worker, b1Bed, _) = await FreshWorkerAndBedsAsync(faisal, fresh: true);
            var checkIn = await MoveAsync(faisal, MovementType.CheckIn, worker.Id, b1Bed.Id);
            Assert.Equal(MovementStatus.Executed, checkIn.Status);
            var grant = (await CommandsOfAsync(faisal, worker.Id, checkIn.Id)).Single();
            var before = (await faisal.GetAsync<AccessControlSummaryDto>("api/access-control/summary")).CompletedToday;

            // Cancelling closes the command (it gets a CompletedAt) but nothing was done at the gate.
            using var cancelled = await faisal.PostAsync($"api/access-control/commands/{grant.Id}/cancel", new CompleteAccessCommandRequest("Issued by mistake"));
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
            Assert.Equal(AccessCommandStatus.Cancelled, (await cancelled.ReadAsync<AccessCommandDto>()).Status);
            Assert.Equal(before, (await faisal.GetAsync<AccessControlSummaryDto>("api/access-control/summary")).CompletedToday);

            // Confirmed by hand at the desk does count.
            var checkOut = await MoveAsync(faisal, MovementType.CheckOut, worker.Id, null);
            var revoke = (await CommandsOfAsync(faisal, worker.Id, checkOut.Id)).Single();
            using var done = await faisal.PostAsync($"api/access-control/commands/{revoke.Id}/complete", new CompleteAccessCommandRequest("Card collected"));
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
            Assert.Equal(before + 1, (await faisal.GetAsync<AccessControlSummaryDto>("api/access-control/summary")).CompletedToday);
        }
        finally
        {
            await SetModeAsync(admin, AccessControlMode.Manual);
        }
    }
}
