using Accommodation.Contracts.Setup;

namespace Accommodation.Api.Data.Entities;

/// <summary>
/// One item of a reference list maintained under Setup (nationalities, worker categories, room types, maintenance
/// request categories, asset manufacturers and models). The rows that use a list store <see cref="Code"/>, so a
/// rename changes every screen at once and the code itself never changes after creation. Built-in items are seeded
/// from the codes the API gives behaviour to (<c>RoomType</c>, <c>WorkerCategory</c>, <c>MaintenanceCategory</c>
/// in the contracts) and cannot be deleted, only retired.
/// </summary>
public sealed class LookupItem : AuditableEntity
{
    public Guid Id { get; set; }
    public LookupKind Kind { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsBuiltIn { get; set; }
    /// <summary>An asset model belongs to a manufacturer; other kinds have no parent.</summary>
    public Guid? ParentId { get; set; }
    public LookupItem? Parent { get; set; }
}

/// <summary>
/// One user-facing text of the apps (a label, button, message, validation or notification text), editable under
/// Setup › Localization. <see cref="Key"/> is the resource key the code asks for; the same key is reused wherever
/// the text has the same meaning, so one edit applies everywhere. The texts the application shipped with
/// (<see cref="DefaultEnglish"/>, <see cref="DefaultArabic"/>) are refreshed from the embedded resource files at
/// every start-up; the live texts follow them until the office edits a row (<see cref="IsCustomized"/>), after which
/// the edit survives deployments. A key of the form <c>Mobile:Name</c> is the field app's own wording where it
/// differs from the office app's.
/// </summary>
public sealed class LocalizationResource : AuditableEntity
{
    public Guid Id { get; set; }
    public string Key { get; set; } = "";
    public string English { get; set; } = "";
    public string? Arabic { get; set; }
    public string DefaultEnglish { get; set; } = "";
    public string? DefaultArabic { get; set; }
    public bool IsCustomized { get; set; }
}
