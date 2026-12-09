using Accommodation.Contracts.Common;

using Accommodation.Contracts.Maintenance;

namespace Accommodation.Contracts.Assets;

/// <summary>What kind of equipment an asset is; it also hints the maintenance category of faults raised against it.</summary>
public enum AssetCategory
{
    Furniture,
    Appliance,
    Electrical,
    Plumbing,
    HVAC,
    Safety,
    Other
}

/// <summary>
/// Life-cycle state. <c>UnderMaintenance</c> is set automatically while a corrective request is open against the
/// asset and cleared when the last one closes; <c>Disposed</c> keeps the record (and its repair history) but hides
/// it from pickers.
/// </summary>
public enum AssetStatus
{
    InService,
    UnderMaintenance,
    OutOfService,
    Disposed
}

public sealed record AssetDto(
    Guid Id,
    string Tag,
    string Name,
    AssetCategory Category,
    string? SerialNumber,
    string? Manufacturer,
    string? Model,
    DateOnly? PurchaseDate,
    decimal? PurchaseCost,
    DateOnly? WarrantyEnd,
    bool UnderWarranty,
    AssetStatus Status,
    Guid BuildingId,
    string BuildingCode,
    string BuildingName,
    Guid? RoomId,
    string? RoomNumber,
    Guid? BedId,
    string? BedCode,
    string? Notes,
    int OpenRequests,
    int TotalRequests,
    decimal RepairCost,
    DateTimeOffset CreatedAt,
    string? NameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(Name, NameAr);
}

/// <summary>An asset with its corrective maintenance history (newest first).</summary>
public sealed record AssetDetailDto(AssetDto Asset, IReadOnlyList<MaintenanceListItemDto> Requests);

/// <summary>Create and update share one body. The status is only honoured for the manual states; see <see cref="AssetStatus"/>.</summary>
public sealed record SaveAssetRequest(
    string Tag,
    string Name,
    AssetCategory Category,
    Guid BuildingId,
    Guid? RoomId,
    Guid? BedId,
    AssetStatus Status = AssetStatus.InService,
    string? SerialNumber = null,
    string? Manufacturer = null,
    string? Model = null,
    DateOnly? PurchaseDate = null,
    decimal? PurchaseCost = null,
    DateOnly? WarrantyEnd = null,
    string? Notes = null,
    string? NameAr = null);

public sealed class AssetFilter
{
    public string? BuildingCode { get; set; }
    public Guid? RoomId { get; set; }
    public AssetCategory? Category { get; set; }
    public AssetStatus? Status { get; set; }
    public bool IncludeDisposed { get; set; }
    public string? Search { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 25;

    public string ToQuery()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(BuildingCode)) parts.Add($"buildingCode={Uri.EscapeDataString(BuildingCode)}");
        if (RoomId is not null) parts.Add($"roomId={RoomId}");
        if (Category is not null) parts.Add($"category={Category}");
        if (Status is not null) parts.Add($"status={Status}");
        if (IncludeDisposed) parts.Add("includeDisposed=true");
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"search={Uri.EscapeDataString(Search)}");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        return string.Join('&', parts);
    }
}
