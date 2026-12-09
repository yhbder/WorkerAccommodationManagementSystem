using System.Net;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Workers;

namespace Accommodation.Api.Tests;

/// <summary>
/// Contracts by rooms: a number of rooms of a stated size counts as rooms × beds per room anywhere in the estate; a
/// contract by specific rooms keeps those rooms for one employer, its beds are the contracted beds, another
/// employer's worker is refused there, and the employer's own worker outside them is an over-contract exception.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ContractRoomTests(ApiFactory factory)
{
    private const string Movements = "api/movements";

    private static async Task<EmployerDto> NewEmployerAsync(HttpClient admin)
    {
        var code = $"R{Guid.NewGuid():N}"[..6].ToUpperInvariant();
        using var resp = await admin.PostAsync("api/employers", new SaveEmployerRequest(code, $"Rooms Employer {code}"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return await resp.ReadAsync<EmployerDto>();
    }

    private static async Task<WorkerDto> NewWorkerAsync(HttpClient http, Guid employerId)
    {
        var number = $"RC{Guid.NewGuid():N}"[..12];
        using var resp = await http.PostAsync("api/workers",
            new SaveWorkerRequest(employerId, number, $"Roomer {number}", "Indian", $"28{Random.Shared.NextInt64(10_000_000, 99_999_999)}", null, null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return await resp.ReadAsync<WorkerDto>();
    }

    private static Task<HttpResponseMessage> MoveAsync(HttpClient http, MovementType type, Guid workerId, Guid? bedId, string? exception = null) =>
        http.PostAsync(Movements, new RequestMovementRequest(type, workerId, bedId, null, exception, null), Guid.NewGuid().ToString());

    private static SaveContractRequest Contract(Guid employerId, string number, DateOnly start, DateOnly end, ContractUnit unit,
        int beds = 0, int rooms = 0, int? bedsPerRoom = null, IReadOnlyList<Guid>? roomIds = null) =>
        new(employerId, number, start, end, beds, null, null, true, unit, rooms, bedsPerRoom, roomIds);

    [Fact]
    public async Task A_contract_by_a_number_of_rooms_counts_rooms_times_beds_per_room()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var employer = await NewEmployerAsync(admin);

        using var missing = await admin.PostAsync("api/contracts", Contract(employer.Id, $"CT-{employer.Code}-1", today, today.AddYears(1), ContractUnit.Rooms, rooms: 3), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("BedsPerRoom", (await missing.ReadProblemAsync()).Errors.Keys);

        using var created = await admin.PostAsync("api/contracts", Contract(employer.Id, $"CT-{employer.Code}-1", today, today.AddYears(1), ContractUnit.Rooms, rooms: 3, bedsPerRoom: 4), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var dto = await created.ReadAsync<ContractDto>();
        Assert.Equal(ContractUnit.Rooms, dto.Unit);
        Assert.Equal((3, 4, 12), (dto.ContractedRooms, dto.BedsPerRoom, dto.ContractedBeds));
        Assert.Equal(12, dto.EmployerContractedBeds);
        Assert.Empty(dto.Rooms);
        Assert.Equal(12, (await admin.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Id == employer.Id).ContractedBeds);

        var cap = await admin.GetAsync<EmployerCapacityDto>($"{Movements}/capacity/{employer.Id}");
        Assert.Equal((12, 12, 12), (cap.ContractedBeds, cap.FreeContractedBeds, cap.FreeOutsideRooms));
        Assert.Empty(cap.ContractedRoomIds);

        // Changing the size changes the beds; switching to beds keeps the typed figure.
        using var resized = await admin.PutAsJsonAsync($"api/contracts/{dto.Id}", Contract(employer.Id, dto.Number, today, today.AddYears(1), ContractUnit.Rooms, rooms: 2, bedsPerRoom: 6), ApiTestClient.Json);
        Assert.Equal(12, (await resized.ReadAsync<ContractDto>()).ContractedBeds);
        using var asBeds = await admin.PutAsJsonAsync($"api/contracts/{dto.Id}", Contract(employer.Id, dto.Number, today, today.AddYears(1), ContractUnit.Beds, beds: 7), ApiTestClient.Json);
        var beds = await asBeds.ReadAsync<ContractDto>();
        Assert.Equal((ContractUnit.Beds, 7, 0), (beds.Unit, beds.ContractedBeds, beds.ContractedRooms));
        Assert.Null(beds.BedsPerRoom);

        using var gone = await admin.DeleteAsync($"api/contracts/{dto.Id}");
        Assert.Equal(HttpStatusCode.NoContent, gone.StatusCode);
    }

    [Fact]
    public async Task A_contract_by_specific_rooms_keeps_the_rooms_for_the_employer()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var employer = await NewEmployerAsync(admin);
        var other = await NewEmployerAsync(admin);

        var b1 = await admin.BuildingAsync("B1");
        var snap = await admin.SnapshotAsync(b1.Id);
        // The demo estate is partly occupied: take the room with the most free beds (at least two); occupants of other
        // employers already in it are left alone by the contract.
        var room = snap.Rooms.OrderByDescending(r => snap.Beds.Count(b => b.RoomId == r.Id && b.Status == BedStatus.Available)).First();
        var roomBeds = snap.Beds.Where(b => b.RoomId == room.Id).OrderBy(b => b.Status == BedStatus.Available ? 0 : 1).ThenBy(b => b.Code).ToList();
        Assert.True(roomBeds.Count(b => b.Status == BedStatus.Available) >= 2, "the test needs a room with two free beds");
        var outsideBed = snap.Beds.First(b => b.RoomId != room.Id && b.Status == BedStatus.Available);

        using var created = await admin.PostAsync("api/contracts",
            Contract(employer.Id, $"CT-{employer.Code}-R", today.AddDays(-1), today.AddDays(60), ContractUnit.SpecificRooms, roomIds: [room.Id]), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var contract = await created.ReadAsync<ContractDto>();
        Assert.Equal(ContractUnit.SpecificRooms, contract.Unit);
        Assert.Equal((1, roomBeds.Count), (contract.ContractedRooms, contract.ContractedBeds));
        var listed = Assert.Single(contract.Rooms);
        Assert.Equal((room.Id, "B1", room.Number, roomBeds.Count), (listed.RoomId, listed.BuildingCode, listed.RoomNumber, listed.Beds));
        Assert.Equal("B1", Assert.Single(contract.Buildings).Code);   // the rooms' building is listed on its own

        var worker1 = await NewWorkerAsync(faisal, employer.Id);
        var worker2 = await NewWorkerAsync(faisal, employer.Id);
        var stranger = await faisal.UnhousedWorkerAsync(fresh: true);
        try
        {
            var cap = await faisal.GetAsync<EmployerCapacityDto>($"{Movements}/capacity/{employer.Id}");
            Assert.Equal(room.Id, Assert.Single(cap.ContractedRoomIds));
            Assert.Equal((roomBeds.Count, 0), (cap.ContractedBeds, cap.FreeOutsideRooms));

            // The recommendation sends the employer's worker to its room and never sends another employer's worker there.
            var ownPicks = await faisal.GetAsync<List<BedRecommendationDto>>($"api/beds/recommend?workerId={worker1.Id}&take=50");
            Assert.Equal(room.Id, ownPicks[0].RoomId);
            Assert.Contains(ownPicks[0].Reasons, r => r.Code == "ContractedRoom");
            var strangerPicks = await faisal.GetAsync<List<BedRecommendationDto>>($"api/beds/recommend?workerId={stranger.Id}&take=50");
            Assert.DoesNotContain(strangerPicks, r => r.RoomId == room.Id);

            // Inside its own room the employer is never over contract; another employer's worker is refused outright.
            using var inside = await MoveAsync(faisal, MovementType.CheckIn, worker1.Id, roomBeds[0].Id);
            Assert.Equal(HttpStatusCode.Created, inside.StatusCode);
            var checkedIn = await inside.ReadAsync<MovementDto>();
            Assert.Equal(MovementStatus.Executed, checkedIn.Status);
            Assert.False(checkedIn.OverContract);

            using var refused = await MoveAsync(faisal, MovementType.CheckIn, stranger.Id, roomBeds[1].Id);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("Room is contracted to another employer", (await refused.ReadProblemAsync()).Title);

            // Outside its rooms the employer has no other contracted bed: an exception under the Warn policy.
            using var noReason = await MoveAsync(faisal, MovementType.CheckIn, worker2.Id, outsideBed.Id);
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
            Assert.Contains("ExceptionReason", (await noReason.ReadProblemAsync()).Errors.Keys);
            using var withReason = await MoveAsync(faisal, MovementType.CheckIn, worker2.Id, outsideBed.Id, "room full of luggage");
            Assert.Equal(HttpStatusCode.Created, withReason.StatusCode);
            var pending = await withReason.ReadAsync<MovementDto>();
            Assert.True(pending.OverContract);
            Assert.Equal(MovementStatus.Requested, pending.Status);
            using var rejected = await admin.PostAsync($"{Movements}/{pending.Id}/reject", new DecideMovementRequest("test"), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);

            // A room is in one contract at a time while the periods overlap, whoever the employer is.
            using var clash = await admin.PostAsync("api/contracts",
                Contract(other.Id, $"CT-{other.Code}-R", today, today.AddDays(10), ContractUnit.SpecificRooms, roomIds: [room.Id]), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
            Assert.Equal("Room already contracted", (await clash.ReadProblemAsync()).Title);
            using var twice = await admin.PostAsync("api/contracts",
                Contract(employer.Id, $"CT-{employer.Code}-R2", today.AddDays(30), today.AddDays(90), ContractUnit.SpecificRooms, roomIds: [room.Id]), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
            using var later = await admin.PostAsync("api/contracts",
                Contract(other.Id, $"CT-{other.Code}-L", today.AddDays(61), today.AddDays(120), ContractUnit.SpecificRooms, roomIds: [room.Id]), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.Created, later.StatusCode);
            using var dropLater = await admin.DeleteAsync($"api/contracts/{(await later.ReadAsync<ContractDto>()).Id}");

            // The contracts report and the list carry the rooms.
            var list = await admin.GetAsync<PagedResult<ContractDto>>($"api/contracts?employerId={employer.Id}&take=10");
            Assert.Equal(room.Number, Assert.Single(Assert.Single(list.Items).Rooms).RoomNumber);
        }
        finally
        {
            using var checkOut = await MoveAsync(faisal, MovementType.CheckOut, worker1.Id, null);
            using var dropped = await admin.DeleteAsync($"api/contracts/{contract.Id}");
        }
        Assert.Equal(BedStatus.Available, (await admin.SnapshotAsync(b1.Id)).Beds.Single(b => b.Id == roomBeds[0].Id).Status);
    }
}
