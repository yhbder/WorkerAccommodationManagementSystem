using Accommodation.Contracts.Common;

namespace Accommodation.Contracts.AccessControl;

/// <summary>How access-control commands leave the system: through the vendor API, or as a daily list for the security desk.</summary>
public enum AccessControlMode
{
    /// <summary>No vendor API: commands wait as Pending and the daily grant/revoke report is worked by hand.</summary>
    Manual,
    /// <summary>Commands are sent to the configured vendor API with automatic retries and daily reconciliation.</summary>
    Api
}

public enum AccessCommandType
{
    Grant,
    Revoke
}

public enum AccessCommandStatus
{
    /// <summary>Waiting to be sent (API mode) or to be done by hand (manual mode).</summary>
    Pending,
    /// <summary>The vendor acknowledged the command.</summary>
    Confirmed,
    /// <summary>Every automatic attempt failed; it needs a retry or manual completion.</summary>
    Failed,
    /// <summary>The security desk did it and confirmed in the system.</summary>
    ManuallyCompleted,
    Cancelled
}

public enum AccessCommandTrigger
{
    CheckIn,
    Transfer,
    CheckOut,
    MoveOut,
    ContractExpired,
    Reconciliation,
    Manual
}

public sealed record AccessGroupDto(
    Guid Id,
    string Code,
    string Name,
    Guid? BuildingId,
    string? BuildingCode,
    string? BuildingName,
    bool IsRestricted,
    bool IsActive,
    string? ExternalId,
    int PendingCommands,
    string? NameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(Name, NameAr);
}

public sealed record SaveAccessGroupRequest(string Code, string Name, Guid? BuildingId, bool IsRestricted, bool IsActive = true, string? ExternalId = null, string? NameAr = null);

public sealed record AccessCommandDto(
    Guid Id,
    AccessCommandType Type,
    AccessCommandStatus Status,
    AccessCommandTrigger Trigger,
    Guid WorkerId,
    string WorkerEmployeeNumber,
    string WorkerName,
    Guid AccessGroupId,
    string GroupCode,
    string GroupName,
    string? BuildingCode,
    Guid? MovementId,
    string? MovementNumber,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    string? LastError,
    string? ExternalReference,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    DateTimeOffset? CompletedAt,
    string? CompletedByName,
    string? CompletionNote);

public sealed record CompleteAccessCommandRequest(string? Note);

/// <summary>Counts for the commands page header plus the mode the system is in.</summary>
public sealed record AccessControlSummaryDto(AccessControlMode Mode, bool ProviderAvailable, int Pending, int Failed, int CompletedToday, DateTimeOffset? LastReconciliationAt, int ReconciliationCommandsLastRun);

public sealed class AccessCommandFilter
{
    public AccessCommandStatus? Status { get; set; }
    public AccessCommandType? Type { get; set; }
    public string? BuildingCode { get; set; }
    public Guid? WorkerId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? Search { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 25;

    public string ToQuery()
    {
        var parts = new List<string>();
        if (Status is not null) parts.Add($"status={Status}");
        if (Type is not null) parts.Add($"type={Type}");
        if (!string.IsNullOrWhiteSpace(BuildingCode)) parts.Add($"buildingCode={Uri.EscapeDataString(BuildingCode)}");
        if (WorkerId is not null) parts.Add($"workerId={WorkerId}");
        if (From is not null) parts.Add($"from={From:yyyy-MM-dd}");
        if (To is not null) parts.Add($"to={To:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"search={Uri.EscapeDataString(Search)}");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        return string.Join('&', parts);
    }
}
