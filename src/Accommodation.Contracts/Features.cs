namespace Accommodation.Contracts;

/// <summary>
/// The feature catalog shared by the API, the web app and the mobile app.
/// Permission names are "{Feature}.{Action}" (e.g. "Inventory.Edit").
/// The API seeds Features.All x PermissionAction into SQL Server; clients only read claims.
/// </summary>
public static class Features
{
    public const string Dashboard = "Dashboard";
    public const string Inventory = "Inventory";
    public const string Beds = "Beds";
    public const string Workers = "Workers";
    public const string Maintenance = "Maintenance";
    public const string Assets = "Assets";
    public const string Movements = "Movements";
    public const string Contracts = "Contracts";
    public const string Reports = "Reports";
    public const string Users = "Users";
    public const string Roles = "Roles";
    public const string Settings = "Settings";
    public const string AccessControl = "AccessControl";
    /// <summary>The reference lists under Setup (nationalities, worker categories, room types, maintenance categories, asset makes and models) and the employers screen.</summary>
    public const string Setup = "Setup";
    /// <summary>The worker inquiry forms (worker data with bed end date, movement history) with their PDF / Excel exports.</summary>
    public const string Inquiries = "Inquiries";
    /// <summary>Setup › Email account: the outgoing SMTP account, the test send and the e-mail log (outbox). Administrators only by default.</summary>
    public const string EmailSetup = "EmailSetup";
    /// <summary>Setup › Notifications: which events notify whom, on which channels, with which templates. Administrators only by default.</summary>
    public const string NotificationSetup = "NotificationSetup";

    public static readonly IReadOnlyList<string> All =
    [
        Dashboard, Inventory, Beds, Workers, Maintenance, Assets,
        Movements, Contracts, Reports, Users, Roles, Settings, AccessControl, Setup, Inquiries, EmailSetup, NotificationSetup
    ];

    public static string Permission(string feature, PermissionAction action) => $"{feature}.{action}";

    /// <summary>Extra permission that unmasks national ID / Iqama numbers and documents.</summary>
    public const string WorkersViewSensitive = "Workers.ViewSensitive";
}

/// <summary>Role names the clients key UI behaviour on (the API seeds them; see DbSeeder).</summary>
public static class WellKnownRoles
{
    /// <summary>The only role maintenance requests are assigned to, so "Assigned to me" is meaningful for it alone.</summary>
    public const string Technician = "Technician";
}

/// <summary>Claim types the API puts in the access token.</summary>
public static class AppClaimTypes
{
    public const string Permission = "permission";
    public const string Building = "building";
    public const string Sensitive = "sensitive";
    public const string Role = "role";
    public const string Name = "name";
    public const string Subject = "sub";
    public const string Wildcard = "*";
}
