using Accommodation.Contracts;
using Accommodation.Contracts.AccessControl;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Import;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Notifications;

namespace Accommodation.Web.Helpers;

/// <summary>Single mapping from domain states to the CSS tokens in app.css. Never inline colors.</summary>
public static class StatusCss
{
    public static string For(BedStatus s) => s switch
    {
        BedStatus.Available => "status-available",
        BedStatus.Occupied => "status-occupied",
        BedStatus.Reserved => "status-reserved",
        BedStatus.UnderMaintenance => "status-maintenance",
        BedStatus.OutOfService => "status-out-of-service",
        _ => "status-out-of-service"
    };

    public static string Icon(BedStatus s) => s switch
    {
        BedStatus.Available => "bi-check-circle",
        BedStatus.Occupied => "bi-person-fill",
        BedStatus.Reserved => "bi-clock",
        BedStatus.UnderMaintenance => "bi-tools",
        BedStatus.OutOfService => "bi-slash-circle",
        _ => "bi-question-circle"
    };

    public static string For(MaintenanceStatus s) => s switch
    {
        MaintenanceStatus.New => "status-reserved",
        MaintenanceStatus.Assigned => "status-occupied",
        MaintenanceStatus.InProgress => "status-maintenance",
        MaintenanceStatus.OnHold => "status-out-of-service",
        MaintenanceStatus.Completed => "status-available",
        MaintenanceStatus.Cancelled => "status-out-of-service",
        _ => "status-out-of-service"
    };

    public static string For(PreventiveOccurrenceStatus s) => s switch
    {
        PreventiveOccurrenceStatus.Scheduled => "status-occupied",
        PreventiveOccurrenceStatus.InProgress => "status-maintenance",
        PreventiveOccurrenceStatus.Completed => "status-available",
        PreventiveOccurrenceStatus.Skipped => "status-out-of-service",
        _ => "status-out-of-service"
    };

    public static string Icon(PreventiveFrequency f) => f switch
    {
        PreventiveFrequency.Daily => "bi-calendar-day",
        PreventiveFrequency.Weekly => "bi-calendar-week",
        PreventiveFrequency.Monthly => "bi-calendar-month",
        PreventiveFrequency.Quarterly => "bi-calendar3",
        PreventiveFrequency.SemiAnnual => "bi-calendar2-range",
        PreventiveFrequency.Annual => "bi-calendar-check",
        _ => "bi-calendar"
    };

    public static string For(MovementStatus s) => s switch
    {
        MovementStatus.Requested => "status-reserved",
        MovementStatus.Approved => "status-occupied",
        MovementStatus.Executed => "status-available",
        MovementStatus.Rejected => "status-maintenance",
        MovementStatus.Cancelled => "status-out-of-service",
        MovementStatus.Expired => "status-out-of-service",
        _ => "status-out-of-service"
    };

    public static string Icon(MovementType t) => t switch
    {
        MovementType.Reservation => "bi-bookmark",
        MovementType.CheckIn => "bi-box-arrow-in-right",
        MovementType.Transfer => "bi-arrow-left-right",
        MovementType.CheckOut => "bi-box-arrow-right",
        MovementType.MoveOut => "bi-door-closed",
        _ => "bi-arrow-left-right"
    };

    public static string For(ContractState s) => s switch
    {
        ContractState.Active => "status-available",
        ContractState.Upcoming => "status-occupied",
        ContractState.Expiring => "status-reserved",
        ContractState.Expired => "status-maintenance",
        ContractState.Terminated => "status-out-of-service",
        _ => "status-out-of-service"
    };

    public static string For(ImportRowStatus s) => s switch
    {
        ImportRowStatus.Created => "status-available",
        ImportRowStatus.Updated => "status-occupied",
        ImportRowStatus.Linked => "status-reserved",
        ImportRowStatus.Skipped => "status-out-of-service",
        _ => "status-error"
    };

    public static string For(AssetStatus s) => s switch
    {
        AssetStatus.InService => "status-available",
        AssetStatus.UnderMaintenance => "status-maintenance",
        AssetStatus.OutOfService => "status-reserved",
        AssetStatus.Disposed => "status-out-of-service",
        _ => "status-out-of-service"
    };

    public static string Icon(AssetCategory c) => c switch
    {
        AssetCategory.Furniture => "bi-lamp",
        AssetCategory.Appliance => "bi-plug",
        AssetCategory.Electrical => "bi-lightning-charge",
        AssetCategory.Plumbing => "bi-droplet",
        AssetCategory.HVAC => "bi-thermometer-half",
        AssetCategory.Safety => "bi-fire",
        _ => "bi-box-seam"
    };

    public static string For(AccessCommandStatus s) => s switch
    {
        AccessCommandStatus.Pending => "status-reserved",
        AccessCommandStatus.Confirmed => "status-available",
        AccessCommandStatus.ManuallyCompleted => "status-available",
        AccessCommandStatus.Failed => "status-maintenance",
        AccessCommandStatus.Cancelled => "status-out-of-service",
        _ => "status-out-of-service"
    };

    public static string Icon(AccessCommandType t) => t == AccessCommandType.Grant ? "bi-door-open" : "bi-door-closed";

    public static string For(MaintenancePriority p) => p switch
    {
        MaintenancePriority.Urgent => "text-danger fw-semibold",
        MaintenancePriority.High => "text-warning-emphasis fw-semibold",
        _ => "text-body-secondary"
    };

    /// <summary>Icon of a maintenance category code; office-added categories get the generic wrench.</summary>
    public static string CategoryIcon(string category) => category switch
    {
        MaintenanceCategory.Electrical => "bi-lightning-charge",
        MaintenanceCategory.Plumbing => "bi-droplet",
        MaintenanceCategory.HVAC => "bi-thermometer-half",
        MaintenanceCategory.Furniture => "bi-lamp",
        MaintenanceCategory.Civil => "bi-bricks",
        MaintenanceCategory.Cleaning => "bi-stars",
        _ => "bi-wrench-adjustable"
    };

    public static string Icon(NotificationType t) => t switch
    {
        NotificationType.RequestAssigned => "bi-person-check",
        NotificationType.RequestOverdue => "bi-alarm",
        NotificationType.IdentityExpiring => "bi-person-vcard",
        NotificationType.MovementApprovalRequested => "bi-hourglass-split",
        NotificationType.MovementDecided => "bi-check2-circle",
        NotificationType.ReservationExpiring => "bi-clock-history",
        NotificationType.ReservationExpired => "bi-clock",
        NotificationType.ContractExpiring => "bi-file-earmark-text",
        NotificationType.ContractExpired => "bi-file-earmark-x",
        NotificationType.PreventiveVisitOverdue => "bi-calendar-x",
        NotificationType.ReportDelivered => "bi-envelope-paper",
        NotificationType.RequestCreated => "bi-tools",
        NotificationType.RequestCompleted => "bi-check2-square",
        NotificationType.PreventiveVisitDue => "bi-calendar-check",
        NotificationType.BedEndDateApproaching => "bi-door-closed",
        NotificationType.InventoryCountSubmitted => "bi-clipboard-check",
        NotificationType.UserAccountCreated => "bi-person-plus",
        NotificationType.PasswordChanged => "bi-key",
        _ => "bi-bell"
    };

    public static string Icon(string feature) => feature switch
    {
        Features.Dashboard => "bi-speedometer2",
        Features.Inventory => "bi-grid-3x3-gap",
        Features.Beds => "bi-door-open",
        Features.Workers => "bi-people",
        Features.Maintenance => "bi-tools",
        Features.Assets => "bi-box-seam",
        Features.Movements => "bi-arrow-left-right",
        Features.Contracts => "bi-file-earmark-text",
        Features.Reports => "bi-file-earmark-bar-graph",
        Features.Users => "bi-person-badge",
        Features.Roles => "bi-shield-lock",
        Features.Settings => "bi-gear",
        Features.AccessControl => "bi-shield-check",
        Features.Inquiries => "bi-search",
        _ => "bi-circle"
    };
}
