namespace Accommodation.Contracts.Setup;

/// <summary>
/// The reference lists the office maintains under Setup. Every list is one kind of lookup item; the entities that
/// use a list store the item's <see cref="LookupItemDto.Code"/>, never its id, so renaming an item changes what
/// every screen shows without touching the rows that use it.
/// </summary>
public enum LookupKind
{
    /// <summary>Workers setup › Nationalities (free list; a worker's Nationality is a code from it).</summary>
    Nationality,
    /// <summary>Workers setup › Worker categories (built-in codes in <see cref="WorkerCategory"/>).</summary>
    WorkerCategory,
    /// <summary>Accommodation setup › Room types (built-in codes in <see cref="RoomType"/>).</summary>
    RoomType,
    /// <summary>Maintenance setup › Maintenance request categories (built-in codes in <see cref="MaintenanceCategory"/>).</summary>
    MaintenanceCategory,
    /// <summary>Asset setup › Asset manufacturers.</summary>
    AssetManufacturer,
    /// <summary>Asset setup › Asset models; each belongs to a manufacturer (<see cref="LookupItemDto.ParentId"/>).</summary>
    AssetModel
}

/// <summary>
/// One item of a reference list. <paramref name="Code"/> is what the data stores and the import files use; it is
/// fixed once created. <paramref name="Name"/> and <paramref name="NameAr"/> are what the screens show.
/// <paramref name="IsBuiltIn"/> items are seeded by the system and cannot be deleted (the API gives their codes
/// behaviour); <paramref name="UsageCount"/> is how many rows currently use the code, which blocks deletion.
/// </summary>
public sealed record LookupItemDto(
    Guid Id,
    LookupKind Kind,
    string Code,
    string Name,
    string? NameAr,
    int SortOrder,
    bool IsActive,
    bool IsBuiltIn,
    Guid? ParentId,
    string? ParentCode,
    int UsageCount);

/// <summary>Create or update an item. On update the code is ignored (it cannot change); ParentId is required for asset models.</summary>
public sealed record SaveLookupItemRequest(
    string Code,
    string Name,
    string? NameAr = null,
    int SortOrder = 0,
    bool IsActive = true,
    Guid? ParentId = null);
