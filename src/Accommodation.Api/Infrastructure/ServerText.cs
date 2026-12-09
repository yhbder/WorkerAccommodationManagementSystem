using System.Globalization;
using System.Text.Json;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Server-generated texts (notification titles and bodies, maintenance timeline entries) are stored twice: as the
/// English sentence, which e-mails, old rows and clients that do not know a code fall back to, and as a message
/// code with its arguments, which the office app renders in the user's language from its own resources
/// (N.{Code}.Title / N.{Code}.Body for notifications, E.{Code} for timeline entries). Argument conventions the
/// clients follow: "@Enum.Member" is an enum label to localise; a code may have a ".One" resource variant that
/// is used when the first argument is "1"; everything else is plain text.
/// </summary>
public static class ServerText
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>JSON array of the arguments in their client form (enums as "@Type.Member", dates as "yyyy-MM-dd HH:mm UTC").</summary>
    public static string Pack(params object?[] args) =>
        JsonSerializer.Serialize(args.Select(a => a switch
        {
            null => "",
            string s => s,
            System.Enum e => EnumArg(e),
            DateTimeOffset d => Date(d),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => a.ToString() ?? ""
        }).ToList(), Json);

    public static IReadOnlyList<string>? Unpack(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize<List<string>>(json, Json); }
        catch (JsonException) { return null; }
    }

    public static string EnumArg(System.Enum value) => $"@{value.GetType().Name}.{value}";
    public static string Date(DateTimeOffset? d) => d is null ? "" : d.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    /// <summary>"InProgress" → "in progress", "UnderMaintenance" → "under maintenance": the English fallback form of an enum member.</summary>
    public static string Words(System.Enum value)
    {
        var s = value.ToString();
        var sb = new System.Text.StringBuilder(s.Length + 4);
        for (var i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i]) && !char.IsUpper(s[i - 1])) sb.Append(' ');
            sb.Append(char.ToLowerInvariant(s[i]));
        }
        return sb.ToString();
    }
}

/// <summary>Timeline entries of a maintenance request: the English text plus the code and arguments the office app localises.</summary>
public static class MaintenanceEvents
{
    public static MaintenanceEvent Created(DateTimeOffset at, Guid? byUserId, string byName) =>
        New(at, byUserId, byName, MaintenanceStatus.New, "Request created", "Created");

    public static MaintenanceEvent ReportedViaQr(DateTimeOffset at, string reporter) =>
        New(at, null, reporter, MaintenanceStatus.New, "Reported through the room QR code", "ReportedViaQr");

    public static MaintenanceEvent RaisedFromInventory(DateTimeOffset at, Guid byUserId, string byName, string roomNumber, DateTimeOffset countedAt, DiscrepancyKind kind) =>
        New(at, byUserId, byName, MaintenanceStatus.New,
            $"Raised from the inventory count of room {roomNumber} on {countedAt:yyyy-MM-dd} ({ServerText.Words(kind)})",
            "RaisedFromInventory", roomNumber, DateOnly.FromDateTime(countedAt.UtcDateTime), kind);

    public static MaintenanceEvent RaisedFromPreventive(DateTimeOffset at, Guid byUserId, string byName, string planTitle) =>
        New(at, byUserId, byName, MaintenanceStatus.New, $"Raised from preventive visit: {planTitle}", "RaisedFromPreventive", planTitle);

    public static MaintenanceEvent Assigned(DateTimeOffset at, Guid? byUserId, string byName, string technicianName, MaintenanceStatus? status) =>
        New(at, byUserId, byName, status, $"Assigned to {technicianName}", "Assigned", technicianName);

    public static MaintenanceEvent StatusChanged(DateTimeOffset at, Guid byUserId, string byName, MaintenanceStatus status) =>
        New(at, byUserId, byName, status, $"Status changed to {ServerText.Words(status)}", "StatusChanged", status);

    /// <summary>A status change with the user's own note: free text, shown as written.</summary>
    public static MaintenanceEvent Note(DateTimeOffset at, Guid byUserId, string byName, MaintenanceStatus status, string note) =>
        New(at, byUserId, byName, status, note, null);

    public static MaintenanceEvent BedUnderMaintenance(DateTimeOffset at, Guid? byUserId, string byName, string bedCode) =>
        New(at, byUserId, byName, null, $"Bed {bedCode} set to Under maintenance", "BedUnderMaintenance", bedCode);

    public static MaintenanceEvent BedBackTo(DateTimeOffset at, Guid byUserId, string byName, string bedCode, BedStatus status) =>
        New(at, byUserId, byName, null, $"Bed {bedCode} back to {ServerText.Words(status)}", "BedBackTo", bedCode, status);

    public static MaintenanceEvent AssetUnderMaintenance(DateTimeOffset at, Guid? byUserId, string byName, string tag) =>
        New(at, byUserId, byName, null, $"Asset {tag} set to Under maintenance", "AssetUnderMaintenance", tag);

    public static MaintenanceEvent AssetBackInService(DateTimeOffset at, Guid byUserId, string byName, string tag) =>
        New(at, byUserId, byName, null, $"Asset {tag} back in service", "AssetBackInService", tag);

    public static MaintenanceEvent New(DateTimeOffset at, Guid? byUserId, string byName, MaintenanceStatus? status, string text, string? code, params object?[] args) =>
        new()
        {
            Id = Guid.NewGuid(), At = at, ByUserId = byUserId, ByName = byName, Status = status, Text = text,
            Code = code, Args = code is null ? null : ServerText.Pack(args)
        };
}
