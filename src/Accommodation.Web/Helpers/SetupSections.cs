using Accommodation.Contracts.Setup;

namespace Accommodation.Web.Helpers;

/// <summary>One management screen under Setup; a lookup list when <see cref="Kind"/> is set, otherwise its own page. <see cref="Policy"/>
/// narrows a screen to users with that permission (the section itself needs Setup.View).</summary>
public sealed record SetupScreen(string Slug, string TitleKey, string Icon, LookupKind? Kind, string? HintKey = null, string? Policy = null)
{
    public string Href => $"/setup/{Slug}";
}

/// <summary>A group of screens, as the sidebar and the Setup landing page show them.</summary>
public sealed record SetupSection(string Key, string Icon, IReadOnlyList<SetupScreen> Screens)
{
    public string Href => Screens[0].Href;
}

/// <summary>
/// The Setup menu: five sections, eleven screens. Each lookup screen edits one <see cref="LookupKind"/>; the
/// employers screen lists the contracting companies (their contracts stay on the Contracts page).
/// </summary>
public static class SetupSections
{
    public static readonly IReadOnlyList<SetupSection> All =
    [
        new("WorkersSetup", "bi-people",
        [
            new("nationalities", "Nationalities", "bi-globe2", LookupKind.Nationality, "SetupHint.Nationality"),
            new("employers", "Employers", "bi-building", null, "SetupHint.Employers"),
            new("worker-categories", "WorkerCategories", "bi-person-vcard", LookupKind.WorkerCategory, "SetupHint.WorkerCategory")
        ]),
        new("AccommodationSetup", "bi-house-door",
        [
            new("room-types", "RoomTypes", "bi-door-open", LookupKind.RoomType, "SetupHint.RoomType")
        ]),
        new("MaintenanceSetup", "bi-tools",
        [
            new("maintenance-categories", "MaintenanceCategories", "bi-wrench-adjustable", LookupKind.MaintenanceCategory, "SetupHint.MaintenanceCategory")
        ]),
        new("AssetSetup", "bi-box-seam",
        [
            new("asset-manufacturers", "AssetManufacturers", "bi-building-gear", LookupKind.AssetManufacturer, "SetupHint.AssetManufacturer"),
            new("asset-models", "AssetModels", "bi-cpu", LookupKind.AssetModel, "SetupHint.AssetModel")
        ]),
        new("SystemSetup", "bi-sliders",
        [
            new("localization", "Localization", "bi-translate", null, "SetupHint.Localization"),
            new("email-account", "EmailAccount", "bi-envelope-at", null, "SetupHint.EmailAccount", "EmailSetup.View"),
            new("email-log", "EmailLog", "bi-envelope-paper", null, "SetupHint.EmailLog", "EmailSetup.View"),
            new("notifications", "NotificationSetup", "bi-bell", null, "SetupHint.NotificationSetup", "NotificationSetup.View")
        ])
    ];

    public static SetupScreen? Find(string slug) =>
        All.SelectMany(s => s.Screens).FirstOrDefault(s => string.Equals(s.Slug, slug, StringComparison.OrdinalIgnoreCase));

    public static SetupSection SectionOf(SetupScreen screen) => All.First(s => s.Screens.Contains(screen));
}
