using System.Net;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Inventory;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class InventoryAndAttachmentTests(ApiFactory factory)
{
    private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    [Fact]
    public async Task Snapshot_has_the_whole_hierarchy_with_derived_room_states()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);
        var b1 = await noor.BuildingAsync("B1");
        var snap = await noor.SnapshotAsync(b1.Id);

        Assert.Equal(3, snap.Floors.Count);
        Assert.Equal(10, snap.Rooms.Count);
        Assert.Equal(40, snap.Beds.Count);
        Assert.All(snap.Rooms, r => Assert.False(string.IsNullOrEmpty(r.QrToken)));
        Assert.Equal(snap.Beds.Count(b => b.Status == BedStatus.Occupied), snap.Rooms.Sum(r => r.OccupiedBeds));
        Assert.All(snap.Beds.Where(b => b.Status == BedStatus.Occupied), b => { Assert.NotNull(b.WorkerName); Assert.NotNull(b.WorkerEmployeeNumber); });
        Assert.True(snap.SnapshotAt <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Submitting_a_count_is_idempotent_and_rejects_stale_snapshots_and_foreign_beds()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);
        var b1 = await noor.BuildingAsync("B1");
        var snap = await noor.SnapshotAsync(b1.Id);
        var room = snap.Rooms.First(r => snap.Beds.Count(b => b.RoomId == r.Id) >= 2);
        var beds = snap.Beds.Where(b => b.RoomId == room.Id).ToList();
        var now = DateTimeOffset.UtcNow;

        var observed = beds.Select((b, i) => new ObservedBed(b.Id, b.Status,
            i == 0 ? (b.Status == BedStatus.Occupied ? BedStatus.Available : BedStatus.Occupied) : b.Status,
            i == 0 ? DiscrepancyKind.Other : DiscrepancyKind.None, null, i == 0 ? "test discrepancy" : null, null)).ToList();
        var request = new SubmitInventoryRequest(b1.Id, room.Id, snap.SnapshotAt, now, observed, "integration test");
        var key = Guid.NewGuid().ToString();

        using var first = await noor.PostAsync("api/inventory/reports", request, key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var report = await first.ReadAsync<InventoryReportDto>();
        Assert.Equal(beds.Count, report.BedsCounted);
        Assert.Equal(1, report.Discrepancies);
        Assert.False(report.Resolved);
        Assert.Equal("Noor Khalid", report.CountedBy);

        using var replay = await noor.PostAsync("api/inventory/reports", request, key);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(report.Id, (await replay.ReadAsync<InventoryReportDto>()).Id);
        Assert.True(replay.Headers.Contains("Idempotent-Replayed"));

        var list = await noor.GetAsync<List<InventoryReportDto>>("api/inventory/reports?buildingCode=B1");
        Assert.Contains(list, r => r.Id == report.Id);

        using var stale = await noor.PostAsync("api/inventory/reports", request with { SnapshotAt = now.AddDays(-2) });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("Snapshot too old", (await stale.ReadProblemAsync()).Title);

        var b2 = await noor.BuildingAsync("B2");
        var foreignBed = (await noor.SnapshotAsync(b2.Id)).Beds.First();
        using var foreign = await noor.PostAsync("api/inventory/reports", request with { Beds = [new ObservedBed(foreignBed.Id, foreignBed.Status, foreignBed.Status, DiscrepancyKind.None, null, null, null)] });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        Assert.Contains("Beds", (await foreign.ReadProblemAsync()).Errors.Keys);

        var sami = await factory.AsAsync(TestUsers.Sami);              // Technician: Inventory.View only
        using var forbidden = await sami.PostAsync("api/inventory/reports", request);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Photos_are_stored_and_served_from_the_public_files_folder()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        using var upload = await ali.PostAsync("api/attachments", new UploadPhotoRequest("MaintenanceRequest", null, OnePixelPng, "image/png", "pixel.png"));
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var attachment = await upload.ReadAsync<AttachmentDto>();
        Assert.StartsWith("/files/", attachment.Url);
        Assert.Equal(70, attachment.SizeBytes);

        using var served = await factory.CreateClient().GetAsync(attachment.Url);   // anonymous: public URL
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/png", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal(70, (await served.Content.ReadAsByteArrayAsync()).Length);

        using var badType = await ali.PostAsync("api/attachments", new UploadPhotoRequest("MaintenanceRequest", null, OnePixelPng, "text/html", null));
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);
        Assert.Contains("ContentType", (await badType.ReadProblemAsync()).Errors.Keys);

        using var badBase64 = await ali.PostAsync("api/attachments", new UploadPhotoRequest("MaintenanceRequest", null, "!!!", "image/png", null));
        Assert.Equal(HttpStatusCode.BadRequest, badBase64.StatusCode);
    }
}
