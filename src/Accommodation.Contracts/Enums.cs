namespace Accommodation.Contracts;

/// <summary>The five bed/room states defined in the proposal.</summary>
public enum BedStatus
{
    Available,
    Occupied,
    Reserved,
    UnderMaintenance,
    OutOfService
}

/// <summary>
/// Room types are a managed list (Setup › Room types, <c>LookupKind.RoomType</c>); a room stores the item's code.
/// These are the built-in codes the API gives behaviour to (supervisor and isolation rooms score differently in
/// bed recommendations); the office can add, rename, translate, reorder and retire items.
/// </summary>
public static class RoomType
{
    public const string Standard = "Standard";
    public const string Supervisor = "Supervisor";
    public const string Family = "Family";
    public const string Isolation = "Isolation";
    public static readonly IReadOnlyList<string> BuiltIn = [Standard, Supervisor, Family, Isolation];
}

public enum MaintenanceStatus
{
    New,
    Assigned,
    InProgress,
    OnHold,
    Completed,
    Cancelled
}

public enum MaintenancePriority
{
    Low,
    Normal,
    High,
    Urgent
}

/// <summary>
/// Maintenance request categories are a managed list (Setup › Maintenance request categories,
/// <c>LookupKind.MaintenanceCategory</c>); requests and preventive plans store the item's code. Built-in codes carry
/// behaviour: an electrical or plumbing issue reported through the public QR form starts at High priority, a bed
/// discrepancy raises a Furniture request, and each has its own icon in the apps.
/// </summary>
public static class MaintenanceCategory
{
    public const string Electrical = "Electrical";
    public const string Plumbing = "Plumbing";
    public const string HVAC = "HVAC";
    public const string Furniture = "Furniture";
    public const string Civil = "Civil";
    public const string Cleaning = "Cleaning";
    public const string Other = "Other";
    public static readonly IReadOnlyList<string> BuiltIn = [Electrical, Plumbing, HVAC, Furniture, Civil, Cleaning, Other];
}

public enum DiscrepancyKind
{
    None,
    BedEmptyButExpectedOccupied,
    BedOccupiedButExpectedEmpty,
    WrongWorker,
    BedDamaged,
    BedMissing,
    Other
}

/// <summary>Every feature gets one permission per action. Export covers Print/Export.</summary>
public enum PermissionAction
{
    View,
    Edit,
    Delete,
    Export
}

/// <summary>
/// Worker categories are a managed list (Setup › Worker categories, <c>LookupKind.WorkerCategory</c>); a worker
/// stores the item's code. Used with the shift to recommend beds that keep similar workers together; Supervisor is
/// the built-in code that matches supervisor rooms.
/// </summary>
public static class WorkerCategory
{
    public const string Labour = "Labour";
    public const string Skilled = "Skilled";
    public const string Supervisor = "Supervisor";
    public const string Driver = "Driver";
    public const string Staff = "Staff";
    public const string Other = "Other";
    public static readonly IReadOnlyList<string> BuiltIn = [Labour, Skilled, Supervisor, Driver, Staff, Other];
}

public enum WorkShift
{
    Day,
    Night,
    Rotating
}
