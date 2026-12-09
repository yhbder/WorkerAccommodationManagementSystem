using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Workers;

namespace Accommodation.Api.Endpoints;

/// <summary>Entity → DTO projections shared by the endpoints.</summary>
public static class Mapping
{
    /// <summary>A building with its figures; SiteName is resolved for the request culture, the building carries both names.</summary>
    public static IQueryable<BuildingDto> ToBuildingDtos(this IQueryable<Building> buildings)
    {
        var ar = Names.Arabic;
        return buildings.Select(b => new BuildingDto(
            b.Id, b.Code, b.Name, b.SiteId, ar && b.Site.NameAr != null && b.Site.NameAr != "" ? b.Site.NameAr : b.Site.Name,
            b.Rooms.Count,
            b.Rooms.SelectMany(r => r.Beds).Count(),
            b.Rooms.SelectMany(r => r.Beds).Count(x => x.Status == BedStatus.Occupied),
            b.Rooms.SelectMany(r => r.Beds).Count(x => x.Status == BedStatus.Available),
            b.Rooms.SelectMany(r => r.Beds).Count(x => x.Status == BedStatus.UnderMaintenance),
            b.Rooms.SelectMany(r => r.Beds).Count(x => x.Status == BedStatus.OutOfService),
            new AddressDto(b.Address.Line, b.Address.ShortAddress, b.Address.Latitude, b.Address.Longitude, b.Address.PlaceId,
                b.Address.BuildingNumber, b.Address.Street, b.Address.District, b.Address.City, b.Address.Region, b.Address.Country, b.Address.PostalCode, b.Address.AdditionalNumber),
            b.NameAr));
    }

    /// <summary>An employer with its contract summary, head count, address and contacts (primary first), translated by EF.</summary>
    public static IQueryable<EmployerDto> ToEmployerDtos(this IQueryable<Employer> employers) =>
        employers.Select(e => new EmployerDto(e.Id, e.Code, e.Name, e.ContractedBeds, e.ContractStart, e.ContractEnd, e.Workers.Count(w => w.IsActive),
            e.ContactName, e.ContactPhone, e.ContactEmail,
            new AddressDto(e.Address.Line, e.Address.ShortAddress, e.Address.Latitude, e.Address.Longitude, e.Address.PlaceId,
                e.Address.BuildingNumber, e.Address.Street, e.Address.District, e.Address.City, e.Address.Region, e.Address.Country, e.Address.PostalCode, e.Address.AdditionalNumber),
            e.Contacts.OrderByDescending(c => c.IsPrimary).ThenBy(c => c.FullName)
                .Select(c => new EmployerContactDto(c.Id, c.FullName, c.JobTitle, c.Mobile, c.Email,
                    new AddressDto(c.Address.Line, c.Address.ShortAddress, c.Address.Latitude, c.Address.Longitude, c.Address.PlaceId,
                        c.Address.BuildingNumber, c.Address.Street, c.Address.District, c.Address.City, c.Address.Region, c.Address.Country, c.Address.PostalCode, c.Address.AdditionalNumber),
                    c.IsPrimary, c.FullNameAr, c.JobTitleAr, c.Phone))
                .ToList(),
            e.NameAr));

    /// <summary>Room state derived from its beds (the room has no state of its own).</summary>
    public static BedStatus RoomStatus(IReadOnlyCollection<Bed> beds)
    {
        if (beds.Count == 0) return BedStatus.OutOfService;
        if (beds.All(b => b.Status == BedStatus.OutOfService)) return BedStatus.OutOfService;
        if (beds.Any(b => b.Status == BedStatus.UnderMaintenance)) return BedStatus.UnderMaintenance;
        var usable = beds.Where(b => b.Status != BedStatus.OutOfService).ToList();
        if (usable.All(b => b.Status == BedStatus.Occupied)) return BedStatus.Occupied;
        if (usable.All(b => b.Status is BedStatus.Occupied or BedStatus.Reserved)) return BedStatus.Reserved;
        return BedStatus.Available;
    }

    public static AttachmentDto ToDto(this Attachment a, AttachmentStorage storage) =>
        new(a.Id, storage.UrlFor(a.RelativePath), a.ContentType, a.SizeBytes, a.UploadedAt);

    public static MaintenanceListItemDto ToListItem(this MaintenanceRequest r, DateTimeOffset now) =>
        new(r.Id, r.Number, r.Building.Code, r.Room?.Number, r.Category, r.Priority, r.Status, r.Description,
            r.ReportedAt, r.DueAt, IsOverdue(r, now), Names.OrNull(r.Technician?.FullName, r.Technician?.FullNameAr));

    public static MaintenanceRequestDto ToDto(this MaintenanceRequest r, IEnumerable<Attachment> photos, AttachmentStorage storage, DateTimeOffset now) =>
        new(r.Id, r.Number, r.BuildingId, r.Building.Code, Names.Of(r.Building.Name, r.Building.NameAr),
            r.RoomId, r.Room?.Number, r.BedId, r.Bed?.Code,
            r.AssetId, r.Asset?.Tag, Names.OrNull(r.Asset?.Name, r.Asset?.NameAr),
            r.Category, r.Priority, r.Status, r.Description,
            r.ReportedByName, r.ReportedAt, r.DueAt, IsOverdue(r, now),
            r.TechnicianId, Names.OrNull(r.Technician?.FullName, r.Technician?.FullNameAr), r.Cost, r.AffectsBedAvailability,
            photos.Select(p => p.ToDto(storage)).ToList(),
            r.Events.OrderBy(e => e.At).Select(e => new MaintenanceEventDto(e.At, e.ByName, e.Status, e.Text, e.Code, ServerText.Unpack(e.Args))).ToList());

    public static bool IsOverdue(MaintenanceRequest r, DateTimeOffset now) => r.IsOpen && r.DueAt is { } due && due < now;

    public static InventoryReportDto ToDto(this InventoryReport r) =>
        new(r.Id, r.BuildingId, r.Building.Code, r.RoomId, r.Room?.Number, r.CountedAt, r.CountedByName,
            r.BedsCounted, r.Discrepancies, r.Resolved, r.ResolutionNote);

    /// <summary>Summary plus lines, room/bed-ordered; photos are matched to the line (or the report) they were linked to.</summary>
    public static InventoryReportDetailDto ToDetailDto(this InventoryReport r, IReadOnlyDictionary<Guid, Bed> beds, IEnumerable<Attachment> photos, AttachmentStorage storage)
    {
        var byEntity = photos.Where(p => p.EntityId is not null)
            .GroupBy(p => p.EntityId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<AttachmentDto>)g.Select(p => p.ToDto(storage)).ToList());
        IReadOnlyList<AttachmentDto> PhotosOf(Guid id) => byEntity.TryGetValue(id, out var list) ? list : [];

        var lines = r.Lines.Select(l =>
            {
                beds.TryGetValue(l.BedId, out var bed);
                return new InventoryReportLineDto(l.Id, l.BedId, bed?.Room.Number ?? "?", bed?.Code ?? "?",
                    l.ExpectedStatus, l.ObservedStatus, l.Discrepancy, l.ObservedWorkerEmployeeNumber, l.Note, PhotosOf(l.Id),
                    l.Resolved, l.ResolutionAction, l.ResolutionNote, l.ResolvedByName, l.ResolvedAt,
                    l.MaintenanceRequestId, l.MaintenanceRequest?.Number);
            })
            .OrderBy(l => l.RoomNumber).ThenBy(l => l.BedCode).ToList();

        return new InventoryReportDetailDto(r.Id, r.BuildingId, r.Building.Code, Names.Of(r.Building.Name, r.Building.NameAr), r.RoomId, r.Room?.Number,
            r.SnapshotAt, r.CountedAt, r.CountedByName, r.BedsCounted, r.Discrepancies,
            r.Resolved, r.ResolutionNote, r.ResolvedByName, r.ResolvedAt, r.Note, PhotosOf(r.Id), lines);
    }

    public static WorkerDto ToDto(this Worker w, Bed? bed, bool unmask) =>
        new(w.Id, w.EmployeeNumber, w.FullName, w.Nationality,
            unmask ? w.NationalId : MaskNationalId(w.NationalId), !unmask, w.Phone,
            w.EmployerId, Names.Of(w.Employer.Name, w.Employer.NameAr),
            bed?.Id, bed?.Code, bed?.Room.Number, bed?.Room.Building.Code,
            w.CheckedInAt, w.ExpectedCheckOut, w.NationalIdExpiry, w.Category, w.Shift, w.FullNameAr);

    public static string MaskNationalId(string id) =>
        id.Length <= 4 ? new string('*', id.Length) : new string('*', id.Length - 4) + id[^4..];
}
