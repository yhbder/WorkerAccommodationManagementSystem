namespace Accommodation.Api.Data.Entities;

/// <summary>
/// A crash report posted by the field app (POST api/client-logs). Bounded: the notification dispatcher's pass
/// deletes rows older than <see cref="RetentionDays"/>. The row is also written to the server log at Error level
/// when it arrives, so it sits next to the API's own errors.
/// </summary>
public sealed class ClientLog
{
    public const int RetentionDays = 90;

    public long Id { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    /// <summary>The signed-in account that posted the report (null once the user row is deleted).</summary>
    public Guid? UserId { get; set; }
    public string? UserName { get; set; }
    public string AppVersion { get; set; } = "";
    public string? BuildNumber { get; set; }
    public string Platform { get; set; } = "";
    public string? DeviceModel { get; set; }
    public string? OsVersion { get; set; }
    public string? LastScreen { get; set; }
    public string Exception { get; set; } = "";
}
