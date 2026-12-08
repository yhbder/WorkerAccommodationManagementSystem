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

public enum RoomType
{
    Standard,
    Supervisor,
    Family,
    Isolation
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

public enum MaintenanceCategory
{
    Electrical,
    Plumbing,
    HVAC,
    Furniture,
    Civil,
    Cleaning,
    Other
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

/// <summary>Worker category, used with the shift to recommend beds that keep similar workers together.</summary>
public enum WorkerCategory
{
    Labour,
    Skilled,
    Supervisor,
    Driver,
    Staff,
    Other
}

public enum WorkShift
{
    Day,
    Night,
    Rotating
}
