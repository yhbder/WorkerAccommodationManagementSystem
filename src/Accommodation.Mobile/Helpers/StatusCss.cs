using Accommodation.Contracts;
using Accommodation.Contracts.Maintenance;

namespace Accommodation.Mobile.Helpers;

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

    public static string For(MaintenancePriority p) => p switch
    {
        MaintenancePriority.Urgent => "text-danger",
        MaintenancePriority.High => "text-warning",
        _ => "text-body-secondary"
    };

    public static string Icon(MaintenanceCategory c) => c switch
    {
        MaintenanceCategory.Electrical => "bi-lightning-charge",
        MaintenanceCategory.Plumbing => "bi-droplet",
        MaintenanceCategory.HVAC => "bi-thermometer-half",
        MaintenanceCategory.Furniture => "bi-lamp",
        MaintenanceCategory.Civil => "bi-bricks",
        MaintenanceCategory.Cleaning => "bi-stars",
        _ => "bi-wrench-adjustable"
    };
}
