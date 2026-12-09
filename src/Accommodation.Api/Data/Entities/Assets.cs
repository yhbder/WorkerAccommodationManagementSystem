using Accommodation.Contracts.Assets;

namespace Accommodation.Api.Data.Entities;

/// <summary>
/// A piece of equipment the camp maintains: an AC unit, water heater, fridge, fire extinguisher, bed frame…
/// It sits in a building and usually in a room (sometimes on a bed). Corrective requests point at it so the
/// repair history and cost can be read per asset.
/// </summary>
public sealed class Asset : AuditableEntity
{
    public Guid Id { get; set; }
    /// <summary>Unique label printed on the equipment, e.g. B1-AC-0012.</summary>
    public string Tag { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public AssetCategory Category { get; set; }
    public string? SerialNumber { get; set; }
    /// <summary>Codes from Setup › Asset manufacturers and Setup › Asset models (the model belongs to the manufacturer).</summary>
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    public decimal? PurchaseCost { get; set; }
    public DateOnly? WarrantyEnd { get; set; }
    public AssetStatus Status { get; set; } = AssetStatus.InService;
    public Guid BuildingId { get; set; }
    public Building Building { get; set; } = null!;
    public Guid? RoomId { get; set; }
    public Room? Room { get; set; }
    public Guid? BedId { get; set; }
    public Bed? Bed { get; set; }
    public string? Notes { get; set; }
    public List<MaintenanceRequest> MaintenanceRequests { get; set; } = [];
}
