using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Settings;
using Accommodation.Contracts.Workers;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class MovementTests(ApiFactory factory)
{
    private const string Movements = "api/movements";

    // ---- helpers ----------------------------------------------------------------------------------

    private static async Task<WorkerDto> NewWorkerAsync(HttpClient http, string employerCode = "ALR")
    {
        var employer = (await http.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Code == employerCode);
        var number = $"MT{Guid.NewGuid():N}"[..12];
        using var resp = await http.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, number, $"Mover {number}", "Indian", $"29{Random.Shared.NextInt64(10_000_000, 99_999_999)}", null, null), Guid.NewGuid().ToString());
        return await resp.ReadAsync<WorkerDto>();
    }

    private static async Task<List<BedDto>> FreeBedsAsync(HttpClient http, string buildingCode)
    {
        var b = await http.BuildingAsync(buildingCode);
        return (await http.SnapshotAsync(b.Id)).Beds.Where(x => x.Status == BedStatus.Available).ToList();
    }

    private static async Task<BedDto> BedAsync(HttpClient http, string buildingCode, Guid bedId)
    {
        var b = await http.BuildingAsync(buildingCode);
        return (await http.SnapshotAsync(b.Id)).Beds.Single(x => x.Id == bedId);
    }

    private static Task<HttpResponseMessage> MoveAsync(HttpClient http, MovementType type, Guid workerId, Guid? bedId, string? reason = null, string? exception = null) =>
        http.PostAsync(Movements, new RequestMovementRequest(type, workerId, bedId, reason, exception, null), Guid.NewGuid().ToString());

    private static Task<HttpResponseMessage> DecideAsync(HttpClient http, Guid id, string verb, string? note = null) =>
        http.PostAsync($"{Movements}/{id}/{verb}", new DecideMovementRequest(note), Guid.NewGuid().ToString());

    /// <summary>Gives the beds back (the suite shares one seeded estate, so later tests must still find free beds).</summary>
    private static async Task CleanUpAsync(HttpClient http, params WorkerDto[] workers)
    {
        foreach (var w in workers)
        {
            using var r = await http.PostAsync($"api/workers/{w.Id}/bed", new AssignBedRequest(null), Guid.NewGuid().ToString());
        }
    }

    private static SaveSystemSettingsRequest ToRequest(SystemSettingsDto s) =>
        new(s.ApproveReservations, s.ApproveCheckIns, s.ApproveTransfers, s.ApproveCheckOuts, s.ApproveMoveOuts,
            s.ReservationExpiryHours, s.OverContractPolicy, s.ContractExpiryWarningDays);

    private static async Task<SystemSettingsDto> SetSettingsAsync(HttpClient admin, Func<SystemSettingsDto, SaveSystemSettingsRequest> change)
    {
        var current = await admin.GetAsync<SystemSettingsDto>("api/settings");
        using var resp = await admin.PutAsJsonAsync("api/settings", change(current), ApiTestClient.Json);
        return await resp.ReadAsync<SystemSettingsDto>();
    }

    // ---- tests ------------------------------------------------------------------------------------

    [Fact]
    public async Task Check_in_transfer_and_check_out_move_the_beds_and_build_the_history()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var worker = await NewWorkerAsync(faisal);
        try
        {
            var first = (await FreeBedsAsync(faisal, "B1")).First();

            using var checkIn = await MoveAsync(faisal, MovementType.CheckIn, worker.Id, first.Id, "Arrived");
            Assert.Equal(HttpStatusCode.Created, checkIn.StatusCode);
            var m1 = await checkIn.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Executed, m1.Status);
            Assert.False(m1.RequiresApproval);
            Assert.Matches(@"^MV-\d{4}-\d{4}$", m1.Number);
            Assert.Null(m1.FromBedId);
            Assert.Equal(first.Id, m1.ToBedId);
            Assert.StartsWith("B1 / ", m1.ToLocation);
            Assert.Equal("Faisal Omar", m1.RequestedBy);
            Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B1", first.Id)).Status);
            var housed = await faisal.GetAsync<WorkerDto>($"api/workers/{worker.Id}");
            Assert.Equal(first.Id, housed.BedId);
            Assert.NotNull(housed.CheckedInAt);

            // The proposal's transfer example: the old bed becomes available, the new one occupied, both stay in the history.
            var second = (await FreeBedsAsync(faisal, "B2")).First();
            using var transfer = await MoveAsync(faisal, MovementType.Transfer, worker.Id, second.Id, "Closer to the site");
            var m2 = await transfer.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Executed, m2.Status);
            Assert.Equal(first.Id, m2.FromBedId);
            Assert.Equal(second.Id, m2.ToBedId);
            Assert.Equal("B1", m2.FromBuildingCode);
            Assert.Equal("B2", m2.ToBuildingCode);
            Assert.Equal(BedStatus.Available, (await BedAsync(faisal, "B1", first.Id)).Status);
            Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B2", second.Id)).Status);

            using var checkOut = await MoveAsync(faisal, MovementType.CheckOut, worker.Id, null, "Contract ended");
            var m3 = await checkOut.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Executed, m3.Status);
            Assert.Equal(second.Id, m3.FromBedId);
            Assert.Null(m3.ToBedId);
            Assert.Equal(BedStatus.Available, (await BedAsync(faisal, "B2", second.Id)).Status);
            var released = await faisal.GetAsync<WorkerDto>($"api/workers/{worker.Id}");
            Assert.Null(released.BedId);
            Assert.Null(released.CheckedInAt);

            var history = await faisal.GetAsync<PagedResult<MovementDto>>($"api/workers/{worker.Id}/movements");
            Assert.Equal([MovementType.CheckOut, MovementType.Transfer, MovementType.CheckIn], history.Items.Select(m => m.Type).ToArray());
            Assert.All(history.Items, m => Assert.Equal(MovementStatus.Executed, m.Status));

            var listed = await faisal.GetAsync<PagedResult<MovementDto>>($"{Movements}?{new MovementFilter { WorkerId = worker.Id, Type = MovementType.Transfer }.ToQuery()}");
            Assert.Equal(m2.Id, Assert.Single(listed.Items).Id);
            var searched = await faisal.GetAsync<PagedResult<MovementDto>>($"{Movements}?{new MovementFilter { Search = m2.Number }.ToQuery()}");
            Assert.Equal(m2.Id, Assert.Single(searched.Items).Id);
        }
        finally { await CleanUpAsync(faisal, worker); }
    }

    [Fact]
    public async Task A_bed_is_never_double_booked_and_a_worker_never_holds_two_beds()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var a = await NewWorkerAsync(faisal);
        var b = await NewWorkerAsync(faisal);
        var c = await NewWorkerAsync(faisal);
        var d = await NewWorkerAsync(faisal);
        try
        {
            var bed = (await FreeBedsAsync(faisal, "B1")).First();
            using var ok = await MoveAsync(faisal, MovementType.CheckIn, a.Id, bed.Id);
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
            using var taken = await MoveAsync(faisal, MovementType.CheckIn, b.Id, bed.Id);
            Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
            Assert.Equal("Bed is occupied", (await taken.ReadProblemAsync()).Title);

            var another = (await FreeBedsAsync(faisal, "B1")).First();
            using var twice = await MoveAsync(faisal, MovementType.CheckIn, a.Id, another.Id);
            Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
            Assert.Equal("Worker already has a bed", (await twice.ReadProblemAsync()).Title);

            using var noBed = await MoveAsync(faisal, MovementType.CheckOut, b.Id, null);
            Assert.Equal(HttpStatusCode.Conflict, noBed.StatusCode);
            Assert.Equal("Worker has no bed", (await noBed.ReadProblemAsync()).Title);

            // Two requests racing for the same free bed: exactly one wins, the other gets the business conflict.
            var contested = (await FreeBedsAsync(faisal, "B2")).First();
            var results = await Task.WhenAll(MoveAsync(faisal, MovementType.CheckIn, c.Id, contested.Id), MoveAsync(faisal, MovementType.CheckIn, d.Id, contested.Id));
            Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            foreach (var r in results) r.Dispose();
            Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B2", contested.Id)).Status);
        }
        finally { await CleanUpAsync(faisal, a, b, c, d); }
    }

    [Fact]
    public async Task Transfers_can_require_approval_which_cannot_be_given_by_the_requester()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var original = await admin.GetAsync<SystemSettingsDto>("api/settings");
        var worker = await NewWorkerAsync(faisal);
        try
        {
            await SetSettingsAsync(admin, s => ToRequest(s) with { ApproveTransfers = true });
            var from = (await FreeBedsAsync(faisal, "B1")).First();
            using var checkIn = await MoveAsync(faisal, MovementType.CheckIn, worker.Id, from.Id);
            Assert.Equal(MovementStatus.Executed, (await checkIn.ReadAsync<MovementDto>()).Status);

            var to = (await FreeBedsAsync(faisal, "B2")).First();
            using var req = await MoveAsync(faisal, MovementType.Transfer, worker.Id, to.Id, "Needs approval");
            Assert.Equal(HttpStatusCode.Created, req.StatusCode);
            var pending = await req.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Requested, pending.Status);
            Assert.True(pending.RequiresApproval);
            Assert.Equal(BedStatus.Available, (await BedAsync(faisal, "B2", to.Id)).Status);      // nothing moved yet
            Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B1", from.Id)).Status);

            var queue = await faisal.GetAsync<PagedResult<MovementDto>>($"{Movements}?{new MovementFilter { Pending = true }.ToQuery()}");
            Assert.Contains(queue.Items, m => m.Id == pending.Id);

            using var self = await DecideAsync(faisal, pending.Id, "approve", "looks fine");
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
            Assert.Equal("Self-approval is not allowed", (await self.ReadProblemAsync()).Title);

            using var approved = await DecideAsync(admin, pending.Id, "approve", "Approved by admin");
            var done = await approved.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Executed, done.Status);
            Assert.Equal("Test Administrator", done.DecidedBy);
            Assert.Equal("Approved by admin", done.DecisionNote);
            Assert.NotNull(done.ExecutedAt);
            Assert.Equal(BedStatus.Available, (await BedAsync(faisal, "B1", from.Id)).Status);
            Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B2", to.Id)).Status);

            // Rejected and cancelled requests leave the beds alone and cannot be approved afterwards.
            var back = (await FreeBedsAsync(faisal, "B1")).First();
            using var req2 = await MoveAsync(faisal, MovementType.Transfer, worker.Id, back.Id);
            var pending2 = await req2.ReadAsync<MovementDto>();
            using var rejected = await DecideAsync(admin, pending2.Id, "reject", "No");
            Assert.Equal(MovementStatus.Rejected, (await rejected.ReadAsync<MovementDto>()).Status);
            using var again = await DecideAsync(admin, pending2.Id, "approve");
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

            using var req3 = await MoveAsync(faisal, MovementType.Transfer, worker.Id, back.Id);
            var pending3 = await req3.ReadAsync<MovementDto>();
            using var cancelled = await DecideAsync(faisal, pending3.Id, "cancel", "Changed my mind");
            Assert.Equal(MovementStatus.Cancelled, (await cancelled.ReadAsync<MovementDto>()).Status);
            Assert.Equal(BedStatus.Available, (await BedAsync(faisal, "B1", back.Id)).Status);
            Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B2", to.Id)).Status);
        }
        finally
        {
            await SetSettingsAsync(admin, _ => ToRequest(original));
            await CleanUpAsync(faisal, worker);
        }
    }

    [Fact]
    public async Task Reservations_hold_a_bed_for_the_worker_until_check_in_expiry_or_cancellation()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var worker = await NewWorkerAsync(faisal);
        var other = await NewWorkerAsync(faisal);
        var late = await NewWorkerAsync(faisal);
        var w3 = await NewWorkerAsync(faisal);
        try
        {
            var bed = (await FreeBedsAsync(faisal, "B1")).First();
            using var res = await MoveAsync(faisal, MovementType.Reservation, worker.Id, bed.Id, "Arriving tomorrow");
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            var reservation = await res.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Executed, reservation.Status);
            Assert.NotNull(reservation.ReservedUntil);
            Assert.True(reservation.ReservedUntil > DateTimeOffset.UtcNow.AddHours(47));          // default 48 h
            var reservedBed = await BedAsync(faisal, "B1", bed.Id);
            Assert.Equal(BedStatus.Reserved, reservedBed.Status);
            Assert.Equal(worker.FullName, reservedBed.ReservedForName);                 // the tile names who the bed is held for
            Assert.Equal(worker.EmployeeNumber, reservedBed.ReservedForEmployeeNumber);

            using var intruder = await MoveAsync(faisal, MovementType.CheckIn, other.Id, bed.Id);
            Assert.Equal(HttpStatusCode.Conflict, intruder.StatusCode);
            Assert.Equal("Bed is reserved for another worker", (await intruder.ReadProblemAsync()).Title);

            using var second = await MoveAsync(faisal, MovementType.Reservation, worker.Id, (await FreeBedsAsync(faisal, "B1")).First().Id);
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
            Assert.Equal("Worker already holds a reservation", (await second.ReadProblemAsync()).Title);

            using var arrive = await MoveAsync(faisal, MovementType.CheckIn, worker.Id, bed.Id);
            Assert.Equal(HttpStatusCode.Created, arrive.StatusCode);
            Assert.Equal(MovementStatus.Executed, (await arrive.ReadAsync<MovementDto>()).Status);
            Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B1", bed.Id)).Status);

            // A reservation that lapses frees the bed: run the scheduler's pass with a clock past its end.
            var held = (await FreeBedsAsync(faisal, "B2")).First();
            using var res2 = await faisal.PostAsync(Movements,
                new RequestMovementRequest(MovementType.Reservation, late.Id, held.Id, null, null, DateTimeOffset.UtcNow.AddHours(1)), Guid.NewGuid().ToString());
            var r2 = await res2.ReadAsync<MovementDto>();
            Assert.Equal(BedStatus.Reserved, (await BedAsync(faisal, "B2", held.Id)).Status);
            using (var scope = factory.Services.CreateScope())
            {
                var expired = await scope.ServiceProvider.GetRequiredService<MovementService>().ExpireReservationsAsync(DateTimeOffset.UtcNow.AddHours(2), CancellationToken.None);
                Assert.True(expired >= 1);
            }
            Assert.Equal(BedStatus.Available, (await BedAsync(faisal, "B2", held.Id)).Status);
            Assert.Equal(MovementStatus.Expired, (await faisal.GetAsync<MovementDto>($"{Movements}/{r2.Id}")).Status);

            // Cancelling an active reservation releases the bed at once.
            var h3 = (await FreeBedsAsync(faisal, "B2")).First();
            using var res3 = await MoveAsync(faisal, MovementType.Reservation, w3.Id, h3.Id);
            var r3 = await res3.ReadAsync<MovementDto>();
            using var cancel = await DecideAsync(faisal, r3.Id, "cancel", "Not coming");
            Assert.Equal(MovementStatus.Cancelled, (await cancel.ReadAsync<MovementDto>()).Status);
            Assert.Equal(BedStatus.Available, (await BedAsync(faisal, "B2", h3.Id)).Status);

            using var past = await faisal.PostAsync(Movements,
                new RequestMovementRequest(MovementType.Reservation, w3.Id, h3.Id, null, null, DateTimeOffset.UtcNow.AddHours(-1)), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        }
        finally { await CleanUpAsync(faisal, worker, other, late, w3); }
    }

    [Fact]
    public async Task Check_ins_beyond_the_contracted_beds_need_an_exception_or_are_blocked()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        using var emp = await admin.PostAsync("api/employers", new SaveEmployerRequest("tst", "Test Employer Ltd"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, emp.StatusCode);
        var employer = await emp.ReadAsync<EmployerDto>();
        Assert.Equal("TST", employer.Code);

        var b1 = await admin.BuildingAsync("B1");
        using var created = await admin.PostAsync("api/contracts",
            new SaveContractRequest(employer.Id, "CT-TST-001", today.AddDays(-1), today.AddDays(90), 1, [b1.Id], "one bed only", true), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var contract = await created.ReadAsync<ContractDto>();
        Assert.Equal(ContractState.Active, contract.State);
        Assert.Equal("B1", Assert.Single(contract.Buildings).Code);
        Assert.Equal(1, contract.EmployerContractedBeds);
        Assert.Equal(0, contract.EmployerOccupiedBeds);

        var w1 = await NewWorkerAsync(faisal, "TST");
        var w2 = await NewWorkerAsync(faisal, "TST");
        var w3 = await NewWorkerAsync(faisal, "TST");
        var original = await admin.GetAsync<SystemSettingsDto>("api/settings");
        try
        {
            var beds = (await FreeBedsAsync(faisal, "B1")).Take(3).ToList();
            using var first = await MoveAsync(faisal, MovementType.CheckIn, w1.Id, beds[0].Id);
            Assert.Equal(MovementStatus.Executed, (await first.ReadAsync<MovementDto>()).Status);
            var cap = await faisal.GetAsync<EmployerCapacityDto>($"{Movements}/capacity/{employer.Id}");
            Assert.Equal((1, 1, 0, 0, OverContractPolicy.Warn), (cap.ContractedBeds, cap.OccupiedBeds, cap.ReservedBeds, cap.FreeContractedBeds, cap.Policy));

            // Warn policy: the second check-in needs a reason and goes through approval as an exception.
            using var noReason = await MoveAsync(faisal, MovementType.CheckIn, w2.Id, beds[1].Id);
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
            Assert.Contains("ExceptionReason", (await noReason.ReadProblemAsync()).Errors.Keys);

            using var withReason = await MoveAsync(faisal, MovementType.CheckIn, w2.Id, beds[1].Id, null, "Urgent arrival cleared by HR");
            Assert.Equal(HttpStatusCode.Created, withReason.StatusCode);
            var pending = await withReason.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Requested, pending.Status);
            Assert.True(pending.OverContract);
            Assert.True(pending.RequiresApproval);
            using var approved = await DecideAsync(admin, pending.Id, "approve");
            Assert.Equal(MovementStatus.Executed, (await approved.ReadAsync<MovementDto>()).Status);
            Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B1", beds[1].Id)).Status);
            Assert.Equal(-1, (await faisal.GetAsync<EmployerCapacityDto>($"{Movements}/capacity/{employer.Id}")).FreeContractedBeds);

            // Block policy: refused outright. Transfers never count against the contract.
            await SetSettingsAsync(admin, s => ToRequest(s) with { OverContractPolicy = OverContractPolicy.Block });
            using var blocked = await MoveAsync(faisal, MovementType.CheckIn, w3.Id, beds[2].Id, null, "please");
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Equal("Employer has no contracted bed left", (await blocked.ReadProblemAsync()).Title);

            using var transfer = await MoveAsync(faisal, MovementType.Transfer, w1.Id, beds[2].Id);
            Assert.Equal(MovementStatus.Executed, (await transfer.ReadAsync<MovementDto>()).Status);
        }
        finally
        {
            await SetSettingsAsync(admin, _ => ToRequest(original));
            await CleanUpAsync(faisal, w1, w2, w3);
        }
    }

    [Fact]
    public async Task Bulk_check_in_validates_every_item_then_moves_all_in_one_transaction()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var workers = new[] { await NewWorkerAsync(faisal), await NewWorkerAsync(faisal), await NewWorkerAsync(faisal) };
        var w4 = await NewWorkerAsync(faisal);
        var w5 = await NewWorkerAsync(faisal);
        try
        {
            var free = (await FreeBedsAsync(faisal, "B2")).Take(3).ToList();
            var items = workers.Zip(free, (w, b) => new BulkMovementItem(w.Id, b.Id)).ToList();

            using var resp = await faisal.PostAsync($"{Movements}/bulk", new BulkMovementRequest(MovementType.CheckIn, items, "New crew arrived", null, true, true), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var result = await resp.ReadAsync<BulkMovementResult>();
            Assert.False(result.PendingApproval);
            Assert.Equal(3, result.Movements.Count);
            Assert.All(result.Movements, m =>
            {
                Assert.Equal(MovementStatus.Executed, m.Status);
                Assert.Equal(result.BatchId, m.BatchId);
                Assert.True(m.KeyHandedOver);
            });
            foreach (var b in free) Assert.Equal(BedStatus.Occupied, (await BedAsync(faisal, "B2", b.Id)).Status);

            // One bad item fails the whole batch and nothing moves.
            var more = (await FreeBedsAsync(faisal, "B2")).First();
            using var bad = await faisal.PostAsync($"{Movements}/bulk",
                new BulkMovementRequest(MovementType.CheckIn, [new(w4.Id, more.Id), new(w5.Id, free[0].Id)], null, null), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            var problem = await bad.ReadProblemAsync();
            Assert.Contains("Items[1]", problem.Errors.Keys);
            Assert.DoesNotContain("Items[0]", problem.Errors.Keys);
            Assert.Equal(BedStatus.Available, (await BedAsync(faisal, "B2", more.Id)).Status);
            Assert.Null((await faisal.GetAsync<WorkerDto>($"api/workers/{w4.Id}")).BedId);

            using var wrongType = await faisal.PostAsync($"{Movements}/bulk",
                new BulkMovementRequest(MovementType.CheckOut, [new(w4.Id, more.Id)], null, null), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);
        }
        finally { await CleanUpAsync(faisal, [.. workers, w4, w5]); }
    }

    [Fact]
    public async Task Contracts_are_listed_with_capacity_and_expiring_ones_name_the_housed_workers()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var seeded = await admin.GetAsync<PagedResult<ContractDto>>("api/contracts");
        Assert.True(seeded.TotalCount >= 3);
        var dlt = seeded.Items.Single(c => c.EmployerCode == "DLT");
        Assert.Equal(24, dlt.ContractedBeds);
        Assert.Equal(ContractState.Expiring, dlt.State);                                   // seeded to end in 45 days
        Assert.Equal(["B1"], dlt.Buildings.Select(b => b.Code).ToArray());
        Assert.True(dlt.EmployerOccupiedBeds > 0);
        Assert.Equal(dlt.EmployerContractedBeds - dlt.EmployerOccupiedBeds, dlt.ContractualGap);

        var expiring = await admin.GetAsync<List<ContractDetailDto>>("api/contracts/expiring");
        var d = expiring.Single(x => x.Contract.Id == dlt.Id);
        Assert.NotEmpty(d.HousedWorkers);
        Assert.All(d.HousedWorkers, w => { Assert.Equal("Delta Facilities", w.EmployerName); Assert.NotNull(w.BedId); Assert.True(w.NationalIdMasked); });

        // A second DLT contract: the employer's beds in force grow and the cached summary on the employer follows.
        var b2 = await admin.BuildingAsync("B2");
        var request = new SaveContractRequest(dlt.EmployerId, "CT-DLT-EXT", today, today.AddMonths(6), 10, [b2.Id], null, true);
        using var created = await admin.PostAsync("api/contracts", request, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ext = await created.ReadAsync<ContractDto>();
        Assert.Equal(ContractState.Active, ext.State);
        Assert.Equal(34, ext.EmployerContractedBeds);
        var employer = (await admin.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Code == "DLT");
        Assert.Equal(34, employer.ContractedBeds);
        Assert.Equal(today.AddMonths(6), employer.ContractEnd);

        using var dup = await admin.PostAsync("api/contracts", request, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        using var badDates = await admin.PostAsync("api/contracts", request with { Number = "CT-DLT-BAD", EndDate = today.AddDays(-1) }, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, badDates.StatusCode);

        using var updated = await admin.PutAsJsonAsync($"api/contracts/{ext.Id}", request with { ContractedBeds = 12 }, ApiTestClient.Json);
        Assert.Equal(36, (await updated.ReadAsync<ContractDto>()).EmployerContractedBeds);

        using var terminated = await admin.DeleteAsync($"api/contracts/{ext.Id}");
        Assert.Equal(HttpStatusCode.NoContent, terminated.StatusCode);
        var active = await admin.GetAsync<PagedResult<ContractDto>>($"api/contracts?{new ContractFilter { EmployerId = dlt.EmployerId }.ToQuery()}");
        Assert.DoesNotContain(active.Items, c => c.Id == ext.Id);
        var all = await admin.GetAsync<PagedResult<ContractDto>>($"api/contracts?{new ContractFilter { EmployerId = dlt.EmployerId, IncludeInactive = true }.ToQuery()}");
        Assert.Equal(ContractState.Terminated, all.Items.Single(c => c.Id == ext.Id).State);
        var after = (await admin.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Code == "DLT");
        Assert.Equal(24, after.ContractedBeds);
        Assert.Equal(dlt.EndDate, after.ContractEnd);

        var ali = await factory.AsAsync(TestUsers.Ali);
        using var denied = await ali.GetAsync("api/contracts");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Settings_are_admin_only_and_validated()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var s = await admin.GetAsync<SystemSettingsDto>("api/settings");
        Assert.Equal(48, s.ReservationExpiryHours);
        Assert.Equal(OverContractPolicy.Warn, s.OverContractPolicy);
        Assert.Equal(60, s.ContractExpiryWarningDays);
        Assert.False(s.ApproveCheckIns);

        using var denied = await faisal.GetAsync("api/settings");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        using var invalid = await admin.PutAsJsonAsync("api/settings", ToRequest(s) with { ReservationExpiryHours = 0 }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("ReservationExpiryHours", (await invalid.ReadProblemAsync()).Errors.Keys);

        var saved = await SetSettingsAsync(admin, x => ToRequest(x) with { ContractExpiryWarningDays = 90 });
        Assert.Equal(90, saved.ContractExpiryWarningDays);
        Assert.Equal("Test Administrator", saved.UpdatedBy);
        await SetSettingsAsync(admin, _ => ToRequest(s));
    }

    [Fact]
    public async Task Bed_changes_from_the_workers_page_are_recorded_as_movements()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var worker = await NewWorkerAsync(faisal);
        var bed = (await FreeBedsAsync(faisal, "B1")).First();

        using var assigned = await faisal.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(bed.Id), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        Assert.Equal(bed.Id, (await assigned.ReadAsync<WorkerDto>()).BedId);
        using var released = await faisal.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(null), Guid.NewGuid().ToString());
        Assert.Null((await released.ReadAsync<WorkerDto>()).BedId);
        using var removed = await admin.DeleteAsync($"api/workers/{worker.Id}");     // Workers.Delete: administrators only
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        var history = await faisal.GetAsync<PagedResult<MovementDto>>($"api/workers/{worker.Id}/movements");
        Assert.Equal([MovementType.MoveOut, MovementType.CheckOut, MovementType.CheckIn], history.Items.Select(m => m.Type).ToArray());
        Assert.All(history.Items, m => Assert.Equal(MovementStatus.Executed, m.Status));
        Assert.Equal("Assigned from the Workers page", history.Items[2].Reason);
        Assert.Equal("Test Administrator", history.Items[0].RequestedBy);

        var ali = await factory.AsAsync(TestUsers.Ali);
        using var denied = await ali.GetAsync(Movements);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }
}
