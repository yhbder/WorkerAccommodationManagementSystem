using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Public;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class PublicFormTests(ApiFactory factory)
{
    // A 1×1 transparent PNG.
    private const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private static async Task<(RoomDto Room, BedDto Bed)> SeededRoomAsync(HttpClient http)
    {
        var b1 = await http.BuildingAsync("B1");
        var snapshot = await http.SnapshotAsync(b1.Id);
        var room = snapshot.Rooms.First(r => !string.IsNullOrEmpty(r.QrToken) && snapshot.Beds.Any(b => b.RoomId == r.Id && b.Status == BedStatus.Available));
        var bed = snapshot.Beds.First(b => b.RoomId == room.Id && b.Status == BedStatus.Available);
        return (room, bed);
    }

    [Fact]
    public async Task Anyone_can_look_up_a_room_by_its_qr_token_without_signing_in()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var (room, _) = await SeededRoomAsync(faisal);

        var anonymous = factory.CreateClient();
        var dto = await anonymous.GetAsync<PublicRoomDto>($"api/public/rooms/{room.QrToken}");
        Assert.Equal("B1", dto.BuildingCode);
        Assert.Equal(room.Number, dto.RoomNumber);
        Assert.Equal(["A", "B", "C", "D"], dto.BedCodes);

        using var unknown = await anonymous.GetAsync("api/public/rooms/NOPE-000");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("Unknown room code", (await unknown.ReadProblemAsync()).Title);
    }

    [Fact]
    public async Task A_report_from_the_qr_form_becomes_a_new_request_the_office_can_see()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var (room, bed) = await SeededRoomAsync(faisal);
        var anonymous = factory.CreateClient();

        var body = new PublicIssueRequest(MaintenanceCategory.Plumbing, "Water leaking under the sink, floor is wet.", "Ahmed", "0551234567",
            bed.Code, true, [new PublicPhoto(TinyPng, "image/png", "leak.png")]);
        using var resp = await anonymous.PostAsJsonAsync($"api/public/rooms/{room.QrToken}/issues", body, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var receipt = await resp.ReadAsync<PublicIssueReceiptDto>();
        Assert.Matches(@"^MR-\d{4}-\d{4}$", receipt.Number);
        Assert.Equal(room.Number, receipt.RoomNumber);
        Assert.Equal(1, receipt.Photos);

        var listed = await faisal.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?search={receipt.Number}");
        var item = Assert.Single(listed.Items);
        var request = await faisal.GetAsync<MaintenanceRequestDto>($"api/maintenance/{item.Id}");
        Assert.Equal(MaintenanceStatus.New, request.Status);
        Assert.Equal(MaintenancePriority.High, request.Priority);                   // plumbing is urgent enough for the 24 h target
        Assert.Equal("QR: Ahmed", request.ReportedBy);
        Assert.Contains("Contact: 0551234567", request.Description);
        Assert.Equal(bed.Id, request.BedId);
        Assert.Single(request.Photos);

        // The flagged bed is now under maintenance.
        var after = (await faisal.SnapshotAsync((await faisal.BuildingAsync("B1")).Id)).Beds.Single(b => b.Id == bed.Id);
        Assert.Equal(BedStatus.UnderMaintenance, after.Status);

        // An anonymous caller still cannot read maintenance data.
        using var denied = await anonymous.GetAsync($"api/maintenance/{item.Id}");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    [Fact]
    public async Task Reports_are_validated_and_photos_are_limited()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var (room, _) = await SeededRoomAsync(faisal);
        var anonymous = factory.CreateClient();
        var url = $"api/public/rooms/{room.QrToken}/issues";

        using var tooShort = await anonymous.PostAsJsonAsync(url, new PublicIssueRequest(MaintenanceCategory.Other, "Bad", null, null, null, false, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        Assert.Contains("Description", (await tooShort.ReadProblemAsync()).Errors.Keys);

        using var wrongBed = await anonymous.PostAsJsonAsync(url, new PublicIssueRequest(MaintenanceCategory.Other, "Window handle is broken", null, null, "Z", false, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, wrongBed.StatusCode);
        Assert.Contains("BedCode", (await wrongBed.ReadProblemAsync()).Errors.Keys);

        var four = Enumerable.Range(0, 4).Select(i => new PublicPhoto(TinyPng, "image/png", $"p{i}.png")).ToList();
        using var tooMany = await anonymous.PostAsJsonAsync(url, new PublicIssueRequest(MaintenanceCategory.Other, "Window handle is broken", null, null, null, false, four), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("Photos", (await tooMany.ReadProblemAsync()).Errors.Keys);

        using var notImage = await anonymous.PostAsJsonAsync(url, new PublicIssueRequest(MaintenanceCategory.Other, "Window handle is broken", null, null, null, false,
            [new PublicPhoto(TinyPng, "application/pdf", "doc.pdf")]), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, notImage.StatusCode);

        using var badPhone = await anonymous.PostAsJsonAsync(url, new PublicIssueRequest(MaintenanceCategory.Other, "Window handle is broken", null, "call me maybe", null, false, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, badPhone.StatusCode);

        using var unknownRoom = await anonymous.PostAsJsonAsync("api/public/rooms/NOPE-000/issues", new PublicIssueRequest(MaintenanceCategory.Other, "Window handle is broken", null, null, null, false, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NotFound, unknownRoom.StatusCode);

        using var anonymousOk = await anonymous.PostAsJsonAsync(url, new PublicIssueRequest(MaintenanceCategory.Cleaning, "Corridor bin overflowing", null, null, null, false, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, anonymousOk.StatusCode);
        var receipt = await anonymousOk.ReadAsync<PublicIssueReceiptDto>();
        var listed = await faisal.GetAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?search={receipt.Number}");
        var request = await faisal.GetAsync<MaintenanceRequestDto>($"api/maintenance/{Assert.Single(listed.Items).Id}");
        Assert.Equal("QR report (anonymous)", request.ReportedBy);
        Assert.Equal(MaintenancePriority.Normal, request.Priority);
    }
}
