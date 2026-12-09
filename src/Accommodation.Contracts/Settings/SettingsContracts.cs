using Accommodation.Contracts.AccessControl;

namespace Accommodation.Contracts.Settings;

/// <summary>What happens when a reservation or check-in would take an employer past its contracted beds.</summary>
public enum OverContractPolicy
{
    /// <summary>Allowed as an exception: the request must carry a reason and always goes through approval.</summary>
    Warn,
    /// <summary>Refused with 409 until the employer's contracted beds are raised.</summary>
    Block
}

/// <summary>Company-wide operational settings (one row, edited by administrators holding Settings.Edit).</summary>
public sealed record SystemSettingsDto(
    bool ApproveReservations,
    bool ApproveCheckIns,
    bool ApproveTransfers,
    bool ApproveCheckOuts,
    bool ApproveMoveOuts,
    /// <summary>How long a temporary reservation holds a bed before it expires automatically.</summary>
    int ReservationExpiryHours,
    OverContractPolicy OverContractPolicy,
    /// <summary>Contracts ending within this many days are flagged as expiring (the proposal uses 60).</summary>
    int ContractExpiryWarningDays,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy,
    AccessControlMode AccessControlMode = AccessControlMode.Manual,
    string? AccessControlBaseUrl = null,
    /// <summary>Workers whose national ID / Iqama expires within this many days are flagged and notified.</summary>
    int NationalIdExpiryWarningDays = 30,
    /// <summary>Google Maps browser key for the address card, as stored in the settings (null when the server configuration applies).</summary>
    string? GoogleMapsApiKey = null);

public sealed record SaveSystemSettingsRequest(
    bool ApproveReservations,
    bool ApproveCheckIns,
    bool ApproveTransfers,
    bool ApproveCheckOuts,
    bool ApproveMoveOuts,
    int ReservationExpiryHours,
    OverContractPolicy OverContractPolicy,
    int ContractExpiryWarningDays,
    AccessControlMode AccessControlMode = AccessControlMode.Manual,
    string? AccessControlBaseUrl = null,
    int NationalIdExpiryWarningDays = 30,
    /// <summary>Null leaves the stored key as it is (older clients); empty clears it.</summary>
    string? GoogleMapsApiKey = null);

/// <summary>What the address card needs from the settings: the Google Maps browser key, or null when none is stored.</summary>
public sealed record GoogleMapsSettingsDto(string? ApiKey);
