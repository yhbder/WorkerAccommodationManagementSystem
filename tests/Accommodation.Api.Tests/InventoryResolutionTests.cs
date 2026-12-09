using System.Net;
using Accommodation.Contracts;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.AccessControl;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class InventoryResolutionTests(ApiFactory factory)
{
    /// <summary>
    /// Submits, as the clerk, a count of a B1 room with two discrepancies: the first occupied bed observed empty
    /// (BedEmptyButExpectedOccupied) and another bed reported damaged. Returns the report and the two beds.
    /// </summary>
    private static async Task<(InventoryReportDto report, BedDto emptyBed, BedDto damagedBed)> SubmitCountAsync(HttpClient noor)
    {
        var b1 = await noor.BuildingAsync("B1");
        var snap = await noor.SnapshotAsync(b1.Id);
        var room = snap.Rooms.First(r =>
            snap.Beds.Count(b => b.RoomId == r.Id) >= 2 && snap.Beds.Any(b => b.RoomId == r.Id && b.Status == BedStatus.Occupied));
        var beds = snap.Beds.Where(b => b.RoomId == room.Id).OrderBy(b => b.Code).ToList();
        var emptyBed = beds.First(b => b.Status == BedStatus.Occupied);
        var damagedBed = beds.First(b => b.Id != emptyBed.Id);

        var observed = beds.Select(b =>
            b.Id == emptyBed.Id ? new ObservedBed(b.Id, b.Status, BedStatus.Available, DiscrepancyKind.BedEmptyButExpectedOccupied, null, "nobody here for a week", null)
            : b.Id == damagedBed.Id ? new ObservedBed(b.Id, b.Status, b.Status, DiscrepancyKind.BedDamaged, null, "broken frame", null)
            : new ObservedBed(b.Id, b.Status, b.Status, DiscrepancyKind.None, null, null, null)).ToList();

        using var resp = await noor.PostAsync("api/inventory/reports",
            new SubmitInventoryRequest(b1.Id, room.Id, snap.SnapshotAt, DateTimeOffset.UtcNow, observed, "resolution test"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var report = await resp.ReadAsync<InventoryReportDto>();
        Assert.Equal(2, report.Discrepancies);
        Assert.False(report.Resolved);
        return (report, emptyBed, damagedBed);
    }

    [Fact]
    public async Task Detail_lists_every_counted_bed_with_room_and_bed_codes()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);
        var (report, emptyBed, damagedBed) = await SubmitCountAsync(noor);

        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var detail = await faisal.GetAsync<InventoryReportDetailDto>($"api/inventory/reports/{report.Id}");

        Assert.Equal(report.BedsCounted, detail.Lines.Count);
        Assert.Equal("B1", detail.BuildingCode);
        Assert.Equal(report.RoomNumber, detail.RoomNumber);
        Assert.Equal("Noor Khalid", detail.CountedBy);
        Assert.Equal("resolution test", detail.Note);
        Assert.Equal(2, detail.Lines.Count(l => l.IsDiscrepancy));
        Assert.All(detail.Lines, l => { Assert.Equal(report.RoomNumber, l.RoomNumber); Assert.False(l.Resolved); Assert.Null(l.Action); });

        var empty = detail.Lines.Single(l => l.BedId == emptyBed.Id);
        Assert.Equal(emptyBed.Code, empty.BedCode);
        Assert.Equal(BedStatus.Occupied, empty.ExpectedStatus);
        Assert.Equal(BedStatus.Available, empty.ObservedStatus);
        Assert.Equal(DiscrepancyKind.BedEmptyButExpectedOccupied, empty.Discrepancy);
        Assert.Equal("nobody here for a week", empty.Note);

        var damaged = detail.Lines.Single(l => l.BedId == damagedBed.Id);
        Assert.Equal(DiscrepancyKind.BedDamaged, damaged.Discrepancy);
        Assert.Equal(damaged.ExpectedStatus, damaged.ObservedStatus);
    }

    [Fact]
    public async Task Resolving_updates_the_bed_raises_a_linked_request_and_closes_the_report()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);
        var (report, emptyBed, damagedBed) = await SubmitCountAsync(noor);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var detail = await faisal.GetAsync<InventoryReportDetailDto>($"api/inventory/reports/{report.Id}");
        var emptyLine = detail.Lines.Single(l => l.BedId == emptyBed.Id);
        var damagedLine = detail.Lines.Single(l => l.BedId == damagedBed.Id);

        // First call: confirm the empty bed only -> the bed is released, the report stays open.
        var key = Guid.NewGuid().ToString();
        var confirmOnly = new ResolveInventoryReportRequest(null, [new ResolveInventoryLineRequest(emptyLine.Id, InventoryResolutionAction.Confirmed, "worker left")]);
        using var first = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve", confirmOnly, key);
        var afterFirst = await first.ReadAsync<InventoryReportDetailDto>();
        Assert.False(afterFirst.Resolved);
        var resolvedEmpty = afterFirst.Lines.Single(l => l.Id == emptyLine.Id);
        Assert.True(resolvedEmpty.Resolved);
        Assert.Equal(InventoryResolutionAction.Confirmed, resolvedEmpty.Action);
        Assert.Equal("worker left", resolvedEmpty.ActionNote);
        Assert.Equal("Faisal Omar", resolvedEmpty.ResolvedBy);
        Assert.NotNull(resolvedEmpty.ResolvedAt);
        Assert.False(afterFirst.Lines.Single(l => l.Id == damagedLine.Id).Resolved);

        var bedNow = (await faisal.SnapshotAsync(report.BuildingId)).Beds.Single(b => b.Id == emptyBed.Id);
        Assert.Equal(BedStatus.Available, bedNow.Status);
        Assert.Null(bedNow.WorkerId);

        // D-025: the worker who was registered in the bed left it through a movement, with the door revoke it brings.
        var former = emptyBed.WorkerId!.Value;
        var checkOut = (await faisal.GetAsync<PagedResult<MovementDto>>($"api/movements?workerId={former}&take=10")).Items
            .Single(m => m.Type == MovementType.CheckOut && m.FromBedId == emptyBed.Id);
        Assert.Equal(MovementStatus.Executed, checkOut.Status);
        Assert.StartsWith("MV-", checkOut.Number);
        Assert.Contains("Inventory count", checkOut.Reason);
        Assert.Contains("worker left", checkOut.Reason);
        Assert.Equal("Faisal Omar", checkOut.ExecutedBy);
        var revoke = (await faisal.GetAsync<PagedResult<AccessCommandDto>>($"api/access-control/commands?workerId={former}&take=50")).Items
            .Single(c => c.MovementId == checkOut.Id);
        Assert.Equal(AccessCommandType.Revoke, revoke.Type);
        Assert.Equal(AccessCommandTrigger.CheckOut, revoke.Trigger);

        using var replay = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve", confirmOnly, key);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True(replay.Headers.Contains("Idempotent-Replayed"));

        // Second call: raise maintenance for the damaged bed with a closing note -> the report is resolved.
        var raise = new ResolveInventoryReportRequest("Checked on site.", [new ResolveInventoryLineRequest(damagedLine.Id, InventoryResolutionAction.RaiseMaintenance, "Replace the broken frame")]);
        using var second = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve", raise, Guid.NewGuid().ToString());
        var resolved = await second.ReadAsync<InventoryReportDetailDto>();
        Assert.True(resolved.Resolved);
        Assert.Equal("Checked on site.", resolved.ResolutionNote);
        Assert.Equal("Faisal Omar", resolved.ResolvedBy);
        Assert.NotNull(resolved.ResolvedAt);
        Assert.All(resolved.Lines.Where(l => l.IsDiscrepancy), l => Assert.True(l.Resolved));

        var raisedLine = resolved.Lines.Single(l => l.Id == damagedLine.Id);
        Assert.Equal(InventoryResolutionAction.RaiseMaintenance, raisedLine.Action);
        Assert.NotNull(raisedLine.MaintenanceRequestId);
        Assert.StartsWith("MR-", raisedLine.MaintenanceRequestNumber);

        var mr = await faisal.GetAsync<MaintenanceRequestDto>($"api/maintenance/{raisedLine.MaintenanceRequestId}");
        Assert.Equal(damagedBed.Id, mr.BedId);
        Assert.Equal(report.RoomId, mr.RoomId);
        Assert.Equal("Replace the broken frame", mr.Description);
        Assert.Equal(MaintenanceStatus.New, mr.Status);
        Assert.Equal(MaintenanceCategory.Furniture, mr.Category);
        Assert.True(mr.AffectsBedAvailability);
        Assert.Contains(mr.Timeline, e => e.Text.Contains("inventory count", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(mr.Timeline, e => e.Code == "RaisedFromInventory" && e.Args is [_, _, "@DiscrepancyKind.BedDamaged"]);

        // The discrepancies report shows how each line was closed: the action, who took it and when, the request it opened and the note.
        using var csvResponse = await faisal.GetAsync($"api/reports/inventory-discrepancies?reportId={report.Id}&format=csv");
        var csv = (await csvResponse.Content.ReadAsStringAsync()).Replace("\r", "");
        Assert.Contains("Resolution,Resolved by,Resolved at,Request,Resolution note", csv);
        Assert.Contains("Raise maintenance,Faisal Omar,", csv);
        Assert.Contains(raisedLine.MaintenanceRequestNumber!, csv);
        Assert.Contains("Replace the broken frame", csv);

        var list = await faisal.GetAsync<List<InventoryReportDto>>("api/inventory/reports?buildingCode=B1");
        Assert.True(list.Single(r => r.Id == report.Id).Resolved);

        // Nothing left to resolve.
        using var again = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve", raise);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("Report already resolved", (await again.ReadProblemAsync()).Title);
    }

    /// <summary>
    /// D-025: confirming a bed found occupied by a worker the system had nowhere checks that worker in through the
    /// movement service, so the Movements page, the worker's profile and the access-control queue all see it.
    /// </summary>
    [Fact]
    public async Task Confirming_a_worker_found_in_an_empty_bed_checks_the_worker_in_with_a_movement_and_a_grant()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var found = await faisal.UnhousedWorkerAsync(fresh: true);

        var noor = await factory.AsAsync(TestUsers.Noor);
        var b1 = await noor.BuildingAsync("B1");
        var snap = await noor.SnapshotAsync(b1.Id);
        var bed = snap.Beds.First(b => b.Status == BedStatus.Available && b.WorkerId is null);
        var observed = snap.Beds.Where(b => b.RoomId == bed.RoomId).Select(b =>
            b.Id == bed.Id ? new ObservedBed(b.Id, b.Status, BedStatus.Occupied, DiscrepancyKind.BedOccupiedButExpectedEmpty, found.EmployeeNumber, "sleeping here since Monday", null)
            : new ObservedBed(b.Id, b.Status, b.Status, DiscrepancyKind.None, null, null, null)).ToList();
        using var submit = await noor.PostAsync("api/inventory/reports",
            new SubmitInventoryRequest(b1.Id, bed.RoomId, snap.SnapshotAt, DateTimeOffset.UtcNow, observed, null), Guid.NewGuid().ToString());
        var report = await submit.ReadAsync<InventoryReportDto>();
        var line = (await faisal.GetAsync<InventoryReportDetailDto>($"api/inventory/reports/{report.Id}")).Lines.Single(l => l.BedId == bed.Id);
        Assert.Equal(found.EmployeeNumber, line.ObservedWorkerEmployeeNumber);

        using var resolve = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve",
            new ResolveInventoryReportRequest(null, [new ResolveInventoryLineRequest(line.Id, InventoryResolutionAction.Confirmed, "card checked")]), Guid.NewGuid().ToString());
        var resolved = await resolve.ReadAsync<InventoryReportDetailDto>();
        Assert.True(resolved.Resolved);

        var bedNow = (await faisal.SnapshotAsync(b1.Id)).Beds.Single(b => b.Id == bed.Id);
        Assert.Equal(BedStatus.Occupied, bedNow.Status);
        Assert.Equal(found.Id, bedNow.WorkerId);
        var worker = await faisal.GetAsync<Accommodation.Contracts.Workers.WorkerDto>($"api/workers/{found.Id}");
        Assert.Equal(bed.Id, worker.BedId);

        var checkIn = (await faisal.GetAsync<PagedResult<MovementDto>>($"api/movements?workerId={found.Id}&take=10")).Items.Single();
        Assert.Equal(MovementType.CheckIn, checkIn.Type);
        Assert.Equal(MovementStatus.Executed, checkIn.Status);
        Assert.Equal(bed.Id, checkIn.ToBedId);
        Assert.StartsWith("MV-", checkIn.Number);
        Assert.Contains("BedOccupiedButExpectedEmpty", checkIn.Reason);
        Assert.Contains("card checked", checkIn.Reason);
        Assert.Equal("Faisal Omar", checkIn.ExecutedBy);

        var grant = (await faisal.GetAsync<PagedResult<AccessCommandDto>>($"api/access-control/commands?workerId={found.Id}&take=50")).Items.Single();
        Assert.Equal(AccessCommandType.Grant, grant.Type);
        Assert.Equal(AccessCommandTrigger.CheckIn, grant.Trigger);
        Assert.Equal(checkIn.Id, grant.MovementId);
        Assert.Equal(checkIn.Number, grant.MovementNumber);
    }

    [Fact]
    public async Task Resolve_validates_lines_and_requires_Inventory_Edit()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);
        var (report, emptyBed, _) = await SubmitCountAsync(noor);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var detail = await faisal.GetAsync<InventoryReportDetailDto>($"api/inventory/reports/{report.Id}");
        var emptyLine = detail.Lines.Single(l => l.BedId == emptyBed.Id);
        var cleanLine = detail.Lines.First(l => !l.IsDiscrepancy);

        var sami = await factory.AsAsync(TestUsers.Sami);              // Technician: Inventory.View only
        using var forbidden = await sami.PostAsync($"api/inventory/reports/{report.Id}/resolve",
            new ResolveInventoryReportRequest(null, [new ResolveInventoryLineRequest(emptyLine.Id, InventoryResolutionAction.Dismissed, null)]));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var empty = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve", new ResolveInventoryReportRequest("note only", []));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        using var foreign = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve",
            new ResolveInventoryReportRequest(null, [new ResolveInventoryLineRequest(Guid.NewGuid(), InventoryResolutionAction.Dismissed, null)]));
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        Assert.Contains("Lines", (await foreign.ReadProblemAsync()).Errors.Keys);

        using var noDiscrepancy = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve",
            new ResolveInventoryReportRequest(null, [new ResolveInventoryLineRequest(cleanLine.Id, InventoryResolutionAction.Dismissed, null)]));
        Assert.Equal(HttpStatusCode.BadRequest, noDiscrepancy.StatusCode);

        // Dismissed keeps the system's state.
        using var dismiss = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve",
            new ResolveInventoryReportRequest(null, [new ResolveInventoryLineRequest(emptyLine.Id, InventoryResolutionAction.Dismissed, "worker was at work")]), Guid.NewGuid().ToString());
        var afterDismiss = await dismiss.ReadAsync<InventoryReportDetailDto>();
        Assert.Equal(InventoryResolutionAction.Dismissed, afterDismiss.Lines.Single(l => l.Id == emptyLine.Id).Action);
        var bed = (await faisal.SnapshotAsync(report.BuildingId)).Beds.Single(b => b.Id == emptyBed.Id);
        Assert.Equal(BedStatus.Occupied, bed.Status);
        Assert.Equal(emptyBed.WorkerId, bed.WorkerId);

        using var twice = await faisal.PostAsync($"api/inventory/reports/{report.Id}/resolve",
            new ResolveInventoryReportRequest(null, [new ResolveInventoryLineRequest(emptyLine.Id, InventoryResolutionAction.Confirmed, null)]));
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Equal("Line already resolved", (await twice.ReadProblemAsync()).Title);

        // The clerk's own scope (B1/B2) also allows resolving; an out-of-scope caller would get 403 from BuildingScope.
        var noorDetail = await noor.GetAsync<InventoryReportDetailDto>($"api/inventory/reports/{report.Id}");
        Assert.Equal(report.Id, noorDetail.Id);
    }
}
