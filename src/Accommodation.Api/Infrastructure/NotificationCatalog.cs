using System.Globalization;
using System.Text.RegularExpressions;
using Accommodation.Contracts;
using Accommodation.Contracts.Notifications;

namespace Accommodation.Api.Infrastructure;

/// <summary>A bilingual value for a template placeholder: Arabic falls back to English when empty (the bilingual-name rule).</summary>
public readonly record struct TemplateValue(string? En, string? Ar = null)
{
    public string For(bool arabic) => (arabic ? Ar ?? En : En ?? Ar) ?? "";
    public static implicit operator TemplateValue(string? en) => new(en);
}

/// <summary>
/// One event the system can notify about. Only events the API actually raises are listed (a trigger in workflow code or
/// a sweep in <see cref="NotificationService"/>); administrators configure channels, recipients, lead time and templates
/// per event under Setup › Notifications, starting from the defaults here.
/// </summary>
public sealed record NotificationEventDefinition(
    string Key,
    string Category,
    NotificationType Type,
    /// <summary>Holders of this permission (in the affected building, when the event has one) are the "managers of the affected building".</summary>
    string? ManagerPermission,
    string[] Placeholders,
    bool SupportsLeadDays,
    bool SupportsBuildingManagers,
    bool SupportsTechnician,
    bool SupportsRequester,
    bool DefaultInApp,
    bool DefaultEmail,
    bool DefaultToBuildingManagers,
    bool DefaultToTechnician,
    bool DefaultToRequester,
    int? DefaultLeadDays,
    bool DefaultOptional,
    string SubjectEn,
    string SubjectAr,
    string BodyEn,
    string BodyAr);

public static class NotificationEvents
{
    public const string MaintenanceRequestCreated = "MaintenanceRequestCreated";
    public const string MaintenanceRequestAssigned = "MaintenanceRequestAssigned";
    public const string MaintenanceRequestCompleted = "MaintenanceRequestCompleted";
    public const string MaintenanceRequestOverdue = "MaintenanceRequestOverdue";
    public const string PreventiveVisitDue = "PreventiveVisitDue";
    public const string PreventiveVisitOverdue = "PreventiveVisitOverdue";
    public const string MovementApprovalRequested = "MovementApprovalRequested";
    public const string MovementBatchApprovalRequested = "MovementBatchApprovalRequested";
    public const string MovementDecided = "MovementDecided";
    public const string ReservationExpiring = "ReservationExpiring";
    public const string ReservationExpired = "ReservationExpired";
    public const string ContractExpiring = "ContractExpiring";
    public const string ContractExpired = "ContractExpired";
    public const string IdentityExpiring = "IdentityExpiring";
    public const string IdentityExpired = "IdentityExpired";
    public const string BedEndDateApproaching = "BedEndDateApproaching";
    public const string InventoryCountSubmitted = "InventoryCountSubmitted";
    public const string UserAccountCreated = "UserAccountCreated";
    public const string PasswordChanged = "PasswordChanged";
}

public static class NotificationCategories
{
    public const string Maintenance = "Maintenance";
    public const string Preventive = "Preventive";
    public const string Movements = "Movements";
    public const string Contracts = "Contracts";
    public const string Workers = "Workers";
    public const string Inventory = "Inventory";
    public const string Accounts = "Accounts";
}

public static class NotificationCatalog
{
    private static string P(string feature, PermissionAction action) => Features.Permission(feature, action);

    public static readonly IReadOnlyList<NotificationEventDefinition> All =
    [
        new(NotificationEvents.MaintenanceRequestCreated, NotificationCategories.Maintenance, NotificationType.RequestCreated, P(Features.Maintenance, PermissionAction.Edit),
            ["RequestNumber", "Location", "Building", "Category", "Priority", "Description", "ReportedBy", "DueDate"],
            SupportsLeadDays: false, SupportsBuildingManagers: true, SupportsTechnician: false, SupportsRequester: false,
            DefaultInApp: true, DefaultEmail: false, DefaultToBuildingManagers: true, DefaultToTechnician: false, DefaultToRequester: false, DefaultLeadDays: null, DefaultOptional: true,
            "New request {RequestNumber} at {Location}", "طلب صيانة جديد {RequestNumber} في {Location}",
            "{Description} Category {Category}, priority {Priority}, reported by {ReportedBy}, due {DueDate}.", "{Description} الفئة {Category}، الأولوية {Priority}، أبلغ عنه {ReportedBy}، الاستحقاق {DueDate}."),

        new(NotificationEvents.MaintenanceRequestAssigned, NotificationCategories.Maintenance, NotificationType.RequestAssigned, P(Features.Maintenance, PermissionAction.Edit),
            ["RequestNumber", "Location", "Building", "Description", "Priority", "DueDate", "AssignedBy", "Technician"],
            false, true, true, false,
            true, true, false, true, false, null, false,
            "{RequestNumber} assigned to you", "{RequestNumber} أُسند إليك",
            "{Location}: {Description} Priority {Priority}, due {DueDate}. Assigned by {AssignedBy}.", "{Location}: {Description} الأولوية {Priority}، الاستحقاق {DueDate}. أسنده {AssignedBy}."),

        new(NotificationEvents.MaintenanceRequestCompleted, NotificationCategories.Maintenance, NotificationType.RequestCompleted, P(Features.Maintenance, PermissionAction.Edit),
            ["RequestNumber", "Location", "Building", "Description", "CompletedBy", "Technician", "CompletedAt"],
            false, true, false, true,
            true, false, false, false, true, null, true,
            "{RequestNumber} completed", "{RequestNumber} أُنجز",
            "{Location}: {Description} Completed by {CompletedBy} on {CompletedAt}.", "{Location}: {Description} أنجزه {CompletedBy} في {CompletedAt}."),

        new(NotificationEvents.MaintenanceRequestOverdue, NotificationCategories.Maintenance, NotificationType.RequestOverdue, P(Features.Maintenance, PermissionAction.Edit),
            ["RequestNumber", "Location", "Building", "Description", "DueDate", "Status", "Technician"],
            false, true, true, false,
            true, true, false, true, false, null, false,
            "{RequestNumber} is overdue", "{RequestNumber} متأخر",
            "{Location}: {Description} Due {DueDate}, still {Status}.", "{Location}: {Description} كان الاستحقاق {DueDate} وما زال {Status}."),

        new(NotificationEvents.PreventiveVisitDue, NotificationCategories.Preventive, NotificationType.PreventiveVisitDue, P(Features.Maintenance, PermissionAction.Edit),
            ["PlanTitle", "Building", "DueDate", "Category", "Technician", "DaysLeft"],
            true, true, true, false,
            true, false, false, true, false, 1, true,
            "Preventive visit due: {PlanTitle}", "زيارة وقائية مستحقة: {PlanTitle}",
            "{Building}: the visit is due on {DueDate}.", "{Building}: الزيارة مستحقة في {DueDate}."),

        new(NotificationEvents.PreventiveVisitOverdue, NotificationCategories.Preventive, NotificationType.PreventiveVisitOverdue, P(Features.Maintenance, PermissionAction.Edit),
            ["PlanTitle", "Building", "DueDate", "Category", "Technician"],
            false, true, true, false,
            true, true, false, true, false, null, false,
            "Preventive visit overdue: {PlanTitle}", "زيارة وقائية متأخرة: {PlanTitle}",
            "{Building}: the visit due {DueDate} has not been completed.", "{Building}: لم تُنجز الزيارة المستحقة في {DueDate}."),

        new(NotificationEvents.MovementApprovalRequested, NotificationCategories.Movements, NotificationType.MovementApprovalRequested, P(Features.Movements, PermissionAction.Edit),
            ["MovementNumber", "MovementType", "WorkerName", "EmployeeNumber", "From", "To", "RequestedBy", "OverContractNote"],
            false, true, false, false,
            true, true, true, false, false, null, false,
            "{MovementNumber} awaits approval", "{MovementNumber} بانتظار الموافقة",
            "{MovementType} for {WorkerName} ({EmployeeNumber}) from {From} to {To}, requested by {RequestedBy}. {OverContractNote}",
            "{MovementType} للعامل {WorkerName} ({EmployeeNumber}) من {From} إلى {To}، طلبها {RequestedBy}. {OverContractNote}"),

        new(NotificationEvents.MovementBatchApprovalRequested, NotificationCategories.Movements, NotificationType.MovementApprovalRequested, P(Features.Movements, PermissionAction.Edit),
            ["Count", "MovementType", "FirstNumber", "RequestedBy"],
            false, true, false, false,
            true, true, true, false, false, null, false,
            "{Count} {MovementType} movement(s) await approval", "{Count} حركة {MovementType} بانتظار الموافقة",
            "A batch of {Count} {MovementType} movement(s) starting with {FirstNumber} was requested by {RequestedBy}.",
            "طلب {RequestedBy} مجموعة من {Count} حركة {MovementType} تبدأ بـ {FirstNumber}."),

        new(NotificationEvents.MovementDecided, NotificationCategories.Movements, NotificationType.MovementDecided, P(Features.Movements, PermissionAction.Edit),
            ["MovementNumber", "MovementType", "WorkerName", "From", "To", "Decision", "DecidedBy", "DecisionNote"],
            false, false, false, true,
            true, true, false, false, true, null, false,
            "{MovementNumber} {Decision}", "{MovementNumber} {Decision}",
            "{MovementType} for {WorkerName} from {From} to {To} was {Decision} by {DecidedBy}. {DecisionNote}",
            "{MovementType} للعامل {WorkerName} من {From} إلى {To} {Decision} بواسطة {DecidedBy}. {DecisionNote}"),

        new(NotificationEvents.ReservationExpiring, NotificationCategories.Movements, NotificationType.ReservationExpiring, P(Features.Movements, PermissionAction.Edit),
            ["MovementNumber", "WorkerName", "Location", "ReservedUntil"],
            false, true, false, true,
            true, false, false, false, true, null, true,
            "Reservation {MovementNumber} expires soon", "الحجز {MovementNumber} ينتهي قريباً",
            "The bed held for {WorkerName} at {Location} is released at {ReservedUntil} unless the worker checks in.",
            "يُحرَّر السرير المحجوز للعامل {WorkerName} في {Location} عند {ReservedUntil} ما لم يسجّل العامل دخوله."),

        new(NotificationEvents.ReservationExpired, NotificationCategories.Movements, NotificationType.ReservationExpired, P(Features.Movements, PermissionAction.Edit),
            ["MovementNumber", "WorkerName", "Location", "ReservedUntil"],
            false, true, false, true,
            true, false, false, false, true, null, true,
            "Reservation {MovementNumber} expired", "انتهى الحجز {MovementNumber}",
            "The bed held for {WorkerName} at {Location} was released; the worker did not check in by {ReservedUntil}.",
            "حُرِّر السرير المحجوز للعامل {WorkerName} في {Location}؛ لم يسجّل العامل دخوله قبل {ReservedUntil}."),

        new(NotificationEvents.ContractExpiring, NotificationCategories.Contracts, NotificationType.ContractExpiring, P(Features.Contracts, PermissionAction.View),
            ["ContractNumber", "Employer", "ContractedBeds", "EndDate", "DaysLeft"],
            true, true, false, false,
            true, true, true, false, false, 60, false,
            "Contract {ContractNumber} ends in {DaysLeft} days", "العقد {ContractNumber} ينتهي خلال {DaysLeft} يوماً",
            "{Employer}: {ContractedBeds} contracted beds until {EndDate}. Renew it or plan the check-outs.",
            "{Employer}: {ContractedBeds} سريراً متعاقداً عليه حتى {EndDate}. جدّد العقد أو خطّط لتسجيل الخروج."),

        new(NotificationEvents.ContractExpired, NotificationCategories.Contracts, NotificationType.ContractExpired, P(Features.Contracts, PermissionAction.View),
            ["ContractNumber", "Employer", "ContractedBeds", "EndDate"],
            false, true, false, false,
            true, true, true, false, false, null, false,
            "Contract {ContractNumber} has expired", "انتهى العقد {ContractNumber}",
            "{Employer}: the contract ended on {EndDate}; housed workers no longer have a contracted bed.",
            "{Employer}: انتهى العقد في {EndDate}؛ لم يعد للعمال المقيمين سرير متعاقد عليه."),

        new(NotificationEvents.IdentityExpiring, NotificationCategories.Workers, NotificationType.IdentityExpiring, P(Features.Workers, PermissionAction.Edit),
            ["WorkerName", "EmployeeNumber", "Employer", "ExpiryDate", "DaysLeft", "Building"],
            true, true, false, false,
            true, true, true, false, false, 30, false,
            "ID of {WorkerName} expires in {DaysLeft} days", "هوية {WorkerName} تنتهي خلال {DaysLeft} يوماً",
            "{WorkerName} ({EmployeeNumber}, {Employer}): national ID / Iqama valid until {ExpiryDate}. Renew it or plan the check-out.",
            "{WorkerName} ({EmployeeNumber}، {Employer}): الهوية / الإقامة صالحة حتى {ExpiryDate}. جدّدها أو خطّط لتسجيل الخروج."),

        new(NotificationEvents.IdentityExpired, NotificationCategories.Workers, NotificationType.IdentityExpiring, P(Features.Workers, PermissionAction.Edit),
            ["WorkerName", "EmployeeNumber", "Employer", "ExpiryDate", "Building"],
            false, true, false, false,
            true, true, true, false, false, null, false,
            "ID of {WorkerName} expired", "انتهت هوية {WorkerName}",
            "{WorkerName} ({EmployeeNumber}, {Employer}): national ID / Iqama expired on {ExpiryDate}. Renew it or plan the check-out.",
            "{WorkerName} ({EmployeeNumber}، {Employer}): انتهت الهوية / الإقامة في {ExpiryDate}. جدّدها أو خطّط لتسجيل الخروج."),

        new(NotificationEvents.BedEndDateApproaching, NotificationCategories.Workers, NotificationType.BedEndDateApproaching, P(Features.Movements, PermissionAction.Edit),
            ["WorkerName", "EmployeeNumber", "Employer", "Location", "Building", "EndDate", "DaysLeft"],
            true, true, false, false,
            true, false, true, false, false, 7, false,
            "Bed of {WorkerName} ends in {DaysLeft} days", "ينتهي سرير {WorkerName} خلال {DaysLeft} يوماً",
            "{WorkerName} ({EmployeeNumber}, {Employer}) at {Location} is expected to check out on {EndDate}. Plan the check-out or extend the stay.",
            "من المتوقع أن يسجّل {WorkerName} ({EmployeeNumber}، {Employer}) في {Location} خروجه في {EndDate}. خطّط لتسجيل الخروج أو مدّد الإقامة."),

        new(NotificationEvents.InventoryCountSubmitted, NotificationCategories.Inventory, NotificationType.InventoryCountSubmitted, P(Features.Inventory, PermissionAction.Edit),
            ["Building", "Room", "CountedBy", "BedsCounted", "Discrepancies", "CountedAt"],
            false, true, false, false,
            true, false, true, false, false, null, true,
            "Inventory count for {Building}: {Discrepancies} discrepancies", "جرد {Building}: {Discrepancies} فروقات",
            "{CountedBy} counted {BedsCounted} beds in {Building} {Room} on {CountedAt}; {Discrepancies} need resolution.",
            "عدّ {CountedBy} {BedsCounted} سريراً في {Building} {Room} في {CountedAt}؛ {Discrepancies} بحاجة إلى معالجة."),

        new(NotificationEvents.UserAccountCreated, NotificationCategories.Accounts, NotificationType.UserAccountCreated, P(Features.Users, PermissionAction.Edit),
            ["FullName", "EmployeeNumber", "Email", "Roles", "CreatedBy", "WebUrl"],
            false, true, false, true,
            true, true, false, false, true, null, false,
            "Your CPC Accommodation account is ready", "حسابك في نظام إسكان CPC جاهز",
            "Hello {FullName}, your account ({EmployeeNumber}) was created by {CreatedBy} with the roles: {Roles}. Sign in at {WebUrl} with the password you were given and change it afterwards.",
            "مرحباً {FullName}، أنشأ {CreatedBy} حسابك ({EmployeeNumber}) بالأدوار: {Roles}. سجّل الدخول عبر {WebUrl} بكلمة المرور التي تسلّمتها ثم غيّرها."),

        new(NotificationEvents.PasswordChanged, NotificationCategories.Accounts, NotificationType.PasswordChanged, P(Features.Users, PermissionAction.Edit),
            ["FullName", "ChangedBy", "ChangedAt"],
            false, true, false, true,
            true, true, false, false, true, null, false,
            "Your password was changed", "تم تغيير كلمة المرور",
            "Hello {FullName}, the password of your account was changed by {ChangedBy} on {ChangedAt}. If this was not you, tell the administrator at once.",
            "مرحباً {FullName}، غيّر {ChangedBy} كلمة مرور حسابك في {ChangedAt}. إن لم تكن أنت، أبلغ مدير النظام فوراً.")
    ];

    private static readonly Dictionary<string, NotificationEventDefinition> ByKey = All.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);

    public static NotificationEventDefinition? Find(string key) => ByKey.GetValueOrDefault(key);

    public static NotificationEventDefinition Get(string key) => Find(key) ?? throw new InvalidOperationException($"Unknown notification event '{key}'.");

    /// <summary>Sample values for the template preview, one per placeholder name used anywhere in the catalogue.</summary>
    public static readonly IReadOnlyDictionary<string, TemplateValue> Samples = new Dictionary<string, TemplateValue>(StringComparer.OrdinalIgnoreCase)
    {
        ["RequestNumber"] = "MR-2026-0042", ["Location"] = "B1 / 204", ["Building"] = new("Building B1", "المبنى B1"), ["Room"] = "204",
        ["Category"] = new("Electrical", "كهرباء"), ["Priority"] = new("high", "عالية"), ["Status"] = new("in progress", "قيد التنفيذ"),
        ["Description"] = new("Corridor socket sparking.", "مقبس الممر يصدر شرراً."), ["ReportedBy"] = new("Faisal Omar", "فيصل عمر"),
        ["DueDate"] = "2026-12-15 14:00 UTC", ["AssignedBy"] = new("Faisal Omar", "فيصل عمر"), ["Technician"] = new("Ali Hassan", "علي حسن"),
        ["CompletedBy"] = new("Ali Hassan", "علي حسن"), ["CompletedAt"] = "2026-12-14 09:30 UTC", ["PlanTitle"] = new("AC filters", "فلاتر التكييف"), ["DaysLeft"] = "3",
        ["MovementNumber"] = "MV-2026-0118", ["MovementType"] = new("Check-in", "تسجيل دخول"), ["WorkerName"] = new("Nadeem Akhtar", "نديم أختر"), ["EmployeeNumber"] = "W-10234",
        ["From"] = "—", ["To"] = "B1 / 204 / C", ["RequestedBy"] = new("Noor Khalid", "نور خالد"), ["OverContractNote"] = "", ["Count"] = "3", ["FirstNumber"] = "MV-2026-0118",
        ["Decision"] = new("approved", "تمت الموافقة عليها"), ["DecidedBy"] = new("Faisal Omar", "فيصل عمر"), ["DecisionNote"] = new("Note: welcome.", "ملاحظة: أهلاً به."),
        ["ReservedUntil"] = "2026-12-12 18:00 UTC", ["ContractNumber"] = "CT-2026-007", ["Employer"] = new("Al Rajhi Contracting", "الراجحي للمقاولات"), ["ContractedBeds"] = "120",
        ["EndDate"] = "2027-01-31", ["ExpiryDate"] = "2027-01-10", ["CountedBy"] = new("Noor Khalid", "نور خالد"), ["BedsCounted"] = "40", ["Discrepancies"] = "2", ["CountedAt"] = "2026-12-09 08:15 UTC",
        ["FullName"] = new("Sara Ahmed", "سارة أحمد"), ["Email"] = "sara.ahmed@cpc.local", ["Roles"] = new("Camp Manager", "مدير المجمع"), ["CreatedBy"] = new("System Administrator", "مدير النظام"),
        ["WebUrl"] = "https://accommodation.cpc.local", ["ChangedBy"] = new("System Administrator", "مدير النظام"), ["ChangedAt"] = "2026-12-09 10:00 UTC"
    };
}

/// <summary>Renders "{Placeholder}" templates. Unknown placeholders render as empty text; the preview reports them.</summary>
public static partial class NotificationTemplates
{
    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9]*)\}")]
    private static partial Regex Placeholder();

    public static string Render(string? template, IReadOnlyDictionary<string, TemplateValue> values, bool arabic)
    {
        if (string.IsNullOrEmpty(template)) return "";
        var text = Placeholder().Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v.For(arabic) : "");
        // Optional fragments (a decision note, an over-contract remark) leave double spaces or a dangling space behind when empty.
        return Regex.Replace(text, @"[ \t]{2,}", " ").Trim();
    }

    /// <summary>The Arabic template when the recipient reads Arabic and one was entered, else the English one.</summary>
    public static string Pick(string en, string? ar, bool arabic) => arabic && !string.IsNullOrWhiteSpace(ar) ? ar : en;

    public static IReadOnlyList<string> Unknown(string? template, IEnumerable<string> known)
    {
        if (string.IsNullOrEmpty(template)) return [];
        var set = known.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Placeholder().Matches(template).Select(m => m.Groups[1].Value).Where(n => !set.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string Date(DateTimeOffset? d) => d is null ? "" : d.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
    public static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
