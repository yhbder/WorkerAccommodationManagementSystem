using System.Data;
using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Data;
using Accommodation.Contracts;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Workers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

/// <summary>
/// Movements under contention, the way a check-in day looks: many requests at once must neither double-book a bed
/// nor fail with a database error, and a transaction must not leave its isolation level behind on the pooled
/// connection (the load test found list queries running SERIALIZABLE after an import had used their connection).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ConcurrencyTests(ApiFactory factory)
{
    /// <summary>An employer of its own with a 100-bed contract, so the seeded employers' limits never decide the outcome.</summary>
    private static async Task<Guid> NewEmployerAsync(HttpClient http)
    {
        var code = $"CC{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        using var created = await http.PostAsync("api/employers", new SaveEmployerRequest(code, $"Racing {code} Co."), Guid.NewGuid().ToString());
        var employer = await created.ReadAsync<EmployerDto>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using var contract = await http.PostAsync("api/contracts",
            new SaveContractRequest(employer.Id, $"CT-{code}", today.AddDays(-1), today.AddYears(1), 100, null, null, true), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, contract.StatusCode);
        return employer.Id;
    }

    private static async Task<WorkerDto> NewWorkerAsync(HttpClient http, Guid employerId)
    {
        var number = $"CC{Guid.NewGuid():N}"[..12];
        using var resp = await http.PostAsync("api/workers",
            new SaveWorkerRequest(employerId, number, $"Racer {number}", "Nepali", $"28{Random.Shared.NextInt64(10_000_000, 99_999_999)}", null, null), Guid.NewGuid().ToString());
        return await resp.ReadAsync<WorkerDto>();
    }

    /// <summary>A fresh room in B2 with <paramref name="count"/> free beds, so earlier tests cannot have used them up.</summary>
    private static async Task<List<BedDto>> NewBedsAsync(HttpClient http, int count)
    {
        var b = await http.BuildingAsync("B2");
        // Floors 100-199 are free in the demo estate (floors must be between -5 and 200); one floor per call.
        var number = Random.Shared.Next(100, 200);
        var floor = await (await http.PostAsync($"api/estate/buildings/{b.Id}/floors", new SaveFloorRequest(number, "Racing"), Guid.NewGuid().ToString())).ReadAsync<FloorDto>();
        var room = await (await http.PostAsync($"api/estate/buildings/{b.Id}/rooms", new SaveRoomRequest(floor.Id, $"R{number}-{Guid.NewGuid():N}"[..8], RoomType.Standard, count), Guid.NewGuid().ToString())).ReadAsync<RoomDto>();
        using var bulk = await http.PostAsync($"api/estate/buildings/{b.Id}/beds/bulk", new BulkBedsRequest(null, room.Id, count, NumericCodes: true), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        var beds = (await http.SnapshotAsync(b.Id)).Beds.Where(x => x.RoomId == room.Id && x.Status == BedStatus.Available).ToList();
        Assert.Equal(count, beds.Count);
        return beds;
    }

    private static Task<HttpResponseMessage> CheckInAsync(HttpClient http, Guid workerId, Guid bedId) =>
        http.PostAsync("api/movements", new RequestMovementRequest(MovementType.CheckIn, workerId, bedId, "Arrived together", null, null), Guid.NewGuid().ToString());

    [Fact]
    public async Task Eight_workers_racing_for_one_bed_leave_exactly_one_in_it()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var bed = (await NewBedsAsync(faisal, 1)).Single();
        var employer = await NewEmployerAsync(faisal);
        var workers = new List<WorkerDto>();
        for (var i = 0; i < 8; i++) workers.Add(await NewWorkerAsync(faisal, employer));

        var responses = await Task.WhenAll(workers.Select(w => CheckInAsync(faisal, w.Id, bed.Id)));
        try
        {
            var statuses = responses.Select(r => r.StatusCode).ToList();
            Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Created));
            Assert.Equal(7, statuses.Count(s => s == HttpStatusCode.Conflict));
            Assert.DoesNotContain(statuses, s => (int)s >= 500);
        }
        finally { foreach (var r in responses) r.Dispose(); }

        var housed = 0;
        foreach (var w in workers) if ((await faisal.GetAsync<WorkerDto>($"api/workers/{w.Id}")).BedId == bed.Id) housed++;
        Assert.Equal(1, housed);
    }

    [Fact]
    public async Task Twelve_simultaneous_check_ins_into_different_beds_all_succeed_with_distinct_numbers()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var beds = await NewBedsAsync(faisal, 12);
        var employer = await NewEmployerAsync(faisal);
        var workers = new List<WorkerDto>();
        for (var i = 0; i < 12; i++) workers.Add(await NewWorkerAsync(faisal, employer));

        var responses = await Task.WhenAll(workers.Select((w, i) => CheckInAsync(faisal, w.Id, beds[i].Id)));
        try
        {
            Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
            var numbers = new List<string>();
            foreach (var r in responses) numbers.Add((await r.ReadAsync<MovementDto>()).Number);
            Assert.Equal(12, numbers.Distinct().Count());
            Assert.All(numbers, n => Assert.StartsWith("MV-", n));
        }
        finally { foreach (var r in responses) r.Dispose(); }
    }

    [Fact]
    public async Task A_serializable_transaction_leaves_the_pooled_connection_at_read_committed()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            _ = await db.SystemSettings.CountAsync();
            await tx.CommitAsync();
        });

        // The next command on this context reuses the same physical connection from the pool.
        var level = await db.Database.SqlQueryRaw<short>("SELECT CAST(transaction_isolation_level AS smallint) AS [Value] FROM sys.dm_exec_sessions WHERE session_id = @@SPID").SingleAsync();
        Assert.Equal(2, level);   // 2 = READ COMMITTED
    }

    [Fact]
    public async Task A_serializable_transaction_disposed_without_commit_or_rollback_also_leaves_read_committed()
    {
        // An exception inside `await using var tx` ends the transaction by disposal: neither the commit nor the
        // rollback event fires, so the reset has to happen when EF closes the connection.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            _ = await db.SystemSettings.CountAsync();
        });

        var level = await db.Database.SqlQueryRaw<short>("SELECT CAST(transaction_isolation_level AS smallint) AS [Value] FROM sys.dm_exec_sessions WHERE session_id = @@SPID").SingleAsync();
        Assert.Equal(2, level);
    }

    [Fact]
    public async Task An_approval_that_waited_for_a_concurrent_check_in_sees_the_bed_taken()
    {
        // The approval reads the movement with its target bed, then waits for the bed's lock while another
        // transaction checks someone else into that bed. Once the lock is granted it must judge the bed as
        // committed (occupied), not as it read it before waiting (available), or the bed changes hands silently.
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var original = await admin.GetAsync<Accommodation.Contracts.Settings.SystemSettingsDto>("api/settings");
        var bed = (await NewBedsAsync(faisal, 1)).Single();
        var employer = await NewEmployerAsync(faisal);
        var requested = await NewWorkerAsync(faisal, employer);
        var other = await NewWorkerAsync(faisal, employer);
        await PutSettingsAsync(admin, original, approveCheckIns: true);
        try
        {
            using var request = await CheckInAsync(faisal, requested.Id, bed.Id);
            var pending = await request.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Requested, pending.Status);

            await using var competing = new Microsoft.Data.SqlClient.SqlConnection(ApiFactory.ConnectionString);
            await competing.OpenAsync();
            await using var tx = (Microsoft.Data.SqlClient.SqlTransaction)await competing.BeginTransactionAsync();
            await using (var take = new Microsoft.Data.SqlClient.SqlCommand(
                "UPDATE [Beds] SET [Status] = N'Occupied', [WorkerId] = @w WHERE [Id] = @b; SELECT @@SPID;", competing, tx))
            {
                take.Parameters.AddWithValue("@w", other.Id);
                take.Parameters.AddWithValue("@b", bed.Id);
                var spid = Convert.ToInt32(await take.ExecuteScalarAsync());

                var approval = admin.PostAsync($"api/movements/{pending.Id}/approve", new DecideMovementRequest("ok"), Guid.NewGuid().ToString());
                await WaitUntilBlockedByAsync(spid);
                await tx.CommitAsync();

                using var approved = await approval;
                Assert.Equal(HttpStatusCode.Conflict, approved.StatusCode);
            }

            Assert.Equal(other.Id, (await faisal.SnapshotAsync((await faisal.BuildingAsync("B2")).Id)).Beds.Single(b => b.Id == bed.Id).WorkerId);
            Assert.Null((await faisal.GetAsync<WorkerDto>($"api/workers/{requested.Id}")).BedId);
            using var cancel = await faisal.PostAsync($"api/movements/{pending.Id}/cancel", new DecideMovementRequest("test"), Guid.NewGuid().ToString());
        }
        finally { await PutSettingsAsync(admin, original, original.ApproveCheckIns); }
    }

    private static async Task PutSettingsAsync(HttpClient admin, Accommodation.Contracts.Settings.SystemSettingsDto s, bool approveCheckIns)
    {
        using var resp = await admin.PutAsJsonAsync("api/settings", new Accommodation.Contracts.Settings.SaveSystemSettingsRequest(s.ApproveReservations, approveCheckIns,
            s.ApproveTransfers, s.ApproveCheckOuts, s.ApproveMoveOuts, s.ReservationExpiryHours, s.OverContractPolicy, s.ContractExpiryWarningDays), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    /// <summary>Waits until some request is blocked by <paramref name="spid"/>'s locks (the approval waiting for the bed).</summary>
    [Fact]
    public async Task A_maintenance_hold_that_waited_for_a_check_in_leaves_the_occupied_bed_alone()
    {
        // Bed writers outside the movement workflow lock the bed row too. A "bed under maintenance" request raised
        // while a check-in into the same bed is committing must wait for it and then see the bed occupied, instead
        // of stamping UnderMaintenance over the fresh check-in from a copy it read before waiting.
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var building = await faisal.BuildingAsync("B2");
        var bed = (await NewBedsAsync(faisal, 1)).Single();
        var employer = await NewEmployerAsync(faisal);
        var occupant = await NewWorkerAsync(faisal, employer);

        await using var competing = new Microsoft.Data.SqlClient.SqlConnection(ApiFactory.ConnectionString);
        await competing.OpenAsync();
        await using var tx = (Microsoft.Data.SqlClient.SqlTransaction)await competing.BeginTransactionAsync();
        await using (var take = new Microsoft.Data.SqlClient.SqlCommand(
            "UPDATE [Beds] SET [Status] = N'Occupied', [WorkerId] = @w WHERE [Id] = @b; SELECT @@SPID;", competing, tx))
        {
            take.Parameters.AddWithValue("@w", occupant.Id);
            take.Parameters.AddWithValue("@b", bed.Id);
            var spid = Convert.ToInt32(await take.ExecuteScalarAsync());

            var hold = admin.PostAsync("api/maintenance",
                new CreateMaintenanceRequest(building.Id, bed.RoomId, bed.Id, MaintenanceCategory.Electrical, MaintenancePriority.Normal, "Socket sparking", true, null),
                Guid.NewGuid().ToString());
            await WaitUntilBlockedByAsync(spid);
            await tx.CommitAsync();

            using var created = await hold;
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var request = await created.ReadAsync<MaintenanceRequestDto>();
            Assert.True(request.AffectsBedAvailability);
        }

        var after = (await faisal.SnapshotAsync(building.Id)).Beds.Single(b => b.Id == bed.Id);
        Assert.Equal(BedStatus.Occupied, after.Status);
        Assert.Equal(occupant.Id, after.WorkerId);
    }

    [Fact]
    public async Task Numbers_reserved_for_an_import_do_not_hold_up_a_check_in()
    {
        // The import reserves its movement numbers on a connection of its own, so its long serializable transaction
        // never holds the counter row: a check-in raised while an import is running gets its number at once, above
        // the block the import reserved.
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var beds = await NewBedsAsync(faisal, 2);
        var employer = await NewEmployerAsync(faisal);
        var first = await NewWorkerAsync(faisal, employer);
        var second = await NewWorkerAsync(faisal, employer);
        var prefix = $"MV-{DateTime.UtcNow.Year}-";

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reservedFrom = 0;
        string? duringNumber = null;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var importLike = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            reservedFrom = await Accommodation.Api.Infrastructure.NumberSequences.NextDetachedAsync(db, prefix, 5, _ => Task.FromResult(0), CancellationToken.None);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var during = await faisal.PostAsync("api/movements", new RequestMovementRequest(MovementType.CheckIn, first.Id, beds[0].Id, "During import", null, null), Guid.NewGuid().ToString())
                .WaitAsync(timeout.Token);
            Assert.Equal(HttpStatusCode.Created, during.StatusCode);
            duringNumber = (await during.ReadAsync<MovementDto>()).Number;
            await importLike.RollbackAsync();
        });

        var tail = int.Parse(duringNumber![prefix.Length..]);
        Assert.True(tail >= reservedFrom + 5, $"{duringNumber} fell inside the block reserved from {reservedFrom}");
        using var later = await CheckInAsync(faisal, second.Id, beds[1].Id);
        Assert.Equal(HttpStatusCode.Created, later.StatusCode);
        Assert.True(int.Parse((await later.ReadAsync<MovementDto>()).Number[prefix.Length..]) > tail);
    }

    private static async Task WaitUntilBlockedByAsync(int spid)
    {
        await using var probe = new Microsoft.Data.SqlClient.SqlConnection(ApiFactory.ConnectionString);
        await probe.OpenAsync();
        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @spid", probe);
        cmd.Parameters.AddWithValue("@spid", spid);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 0)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), "The approval never waited for the bed lock.");
            await Task.Delay(50);
        }
    }
}
