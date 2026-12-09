namespace Accommodation.Contracts.Inquiries;

/// <summary>How the expiry-date filter of the worker inquiries compares the ID / Iqama expiry with the given date(s).</summary>
public enum DateOperator
{
    /// <summary>expiry &gt; date</summary>
    GreaterThan,
    /// <summary>expiry &lt; date</summary>
    LessThan,
    /// <summary>expiry = date</summary>
    Equal,
    /// <summary>expiry &lt;= date</summary>
    LessOrEqual,
    /// <summary>expiry &gt;= date</summary>
    GreaterOrEqual,
    /// <summary>expiry &lt;&gt; date (workers without an expiry date are included)</summary>
    NotEqual,
    /// <summary>date &lt;= expiry &lt;= second date, both ends included</summary>
    Between
}

/// <summary>
/// Filters shared by the two worker inquiries. Every filter is applied in the API query, so the grid, the PDF and
/// the Excel file always show the same rows. <see cref="Lang"/> ("en" or "ar") picks the language of the exported
/// file's headings; the JSON is language-neutral.
/// </summary>
public sealed class WorkerInquiryFilter
{
    public Guid? EmployerId { get; set; }
    /// <summary>A nationality code from Setup › Nationalities.</summary>
    public string? Nationality { get; set; }
    public DateOperator? ExpiryOperator { get; set; }
    /// <summary>The date compared with the ID / Iqama expiry; the lower bound for Between.</summary>
    public DateOnly? ExpiryDate { get; set; }
    /// <summary>The upper bound for Between; ignored by the other operators.</summary>
    public DateOnly? ExpiryTo { get; set; }
    /// <summary>Matches the employee number or the name.</summary>
    public string? Search { get; set; }
    /// <summary>Movement history only: restrict to these workers (one or several).</summary>
    public List<Guid> WorkerIds { get; set; } = [];
    public string? Lang { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 50;

    public string ToQuery(bool paged = true)
    {
        var parts = new List<string>();
        if (EmployerId is not null) parts.Add($"employerId={EmployerId}");
        if (!string.IsNullOrWhiteSpace(Nationality)) parts.Add($"nationality={Uri.EscapeDataString(Nationality)}");
        if (ExpiryOperator is not null) parts.Add($"expiryOp={ExpiryOperator}");
        if (ExpiryDate is not null) parts.Add($"expiryDate={ExpiryDate:yyyy-MM-dd}");
        if (ExpiryTo is not null) parts.Add($"expiryTo={ExpiryTo:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"search={Uri.EscapeDataString(Search)}");
        foreach (var id in WorkerIds) parts.Add($"workerIds={id}");
        if (!string.IsNullOrWhiteSpace(Lang)) parts.Add($"lang={Uri.EscapeDataString(Lang)}");
        if (paged) { parts.Add($"skip={Skip}"); parts.Add($"take={Take}"); }
        return string.Join('&', parts);
    }
}

/// <summary>
/// One worker with the bed they hold now. <see cref="BedStart"/> is when the current bed was taken (the executed
/// check-in or transfer into it); <see cref="BedEndDate"/> is the worker's expected check-out, the planned end of the
/// assignment (bed assignments are not a separate record: the bed row points at the worker and the worker row
/// carries the dates); <see cref="ContractEnd"/> is the end of the employer contract that covers the bed (the
/// contract by specific rooms holding the room, else the employer's contract in force). NationalId is masked
/// unless the caller holds Workers.ViewSensitive.
/// </summary>
public sealed record WorkerBedInquiryRowDto(
    Guid WorkerId,
    string EmployeeNumber,
    string FullName,
    string? Nationality,
    string NationalId,
    bool NationalIdMasked,
    DateOnly? NationalIdExpiry,
    string? Phone,
    string? Category,
    WorkShift? Shift,
    Guid EmployerId,
    string EmployerCode,
    string EmployerName,
    Guid? BedId,
    string? SiteCode,
    string? SiteName,
    string? BuildingCode,
    string? BuildingName,
    string? FloorName,
    string? RoomNumber,
    string? BedCode,
    DateTimeOffset? BedStart,
    DateOnly? BedEndDate,
    string? ContractNumber,
    DateOnly? ContractEnd);

/// <summary>
/// One movement of a worker's accommodation history. <see cref="Start"/> is when it was executed (requested, while
/// it still waits); <see cref="End"/> is when the worker later left the bed the movement put them in (null while
/// they still hold it, or when the movement gave no bed).
/// </summary>
public sealed record WorkerMovementInquiryRowDto(
    Guid WorkerId,
    string EmployeeNumber,
    string FullName,
    string? Nationality,
    DateOnly? NationalIdExpiry,
    Guid EmployerId,
    string EmployerName,
    Guid MovementId,
    string MovementNumber,
    Accommodation.Contracts.Movements.MovementType Type,
    Accommodation.Contracts.Movements.MovementStatus Status,
    string? FromLocation,
    string? ToLocation,
    DateTimeOffset Start,
    DateTimeOffset? End,
    string RecordedBy,
    string? Reason);

/// <summary>Paged by worker: a page holds whole histories, never half of one.</summary>
public sealed record WorkerMovementInquiryResultDto(IReadOnlyList<WorkerMovementInquiryRowDto> Items, int TotalWorkers, int TotalMovements, int Skip, int Take);
