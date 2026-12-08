using System.Data;
using System.Net;
using Accommodation.Api.Data;
using Accommodation.Contracts;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inventory;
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
}
