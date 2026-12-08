namespace Accommodation.Contracts.Diagnostics;

/// <summary>
/// A crash (or contained render error) the field app recorded on the device and posts on its next start.
/// Small by design: the exception text is capped by the API at <see cref="MaxExceptionLength"/> characters,
/// and nothing about the account (tokens, credentials) is ever part of it.
/// </summary>
public sealed record ClientLogRequest(
    string AppVersion,
    string? BuildNumber,
    /// <summary>Android, iOS, WinUI, MacCatalyst (DeviceInfo.Platform as text).</summary>
    string Platform,
    string? DeviceModel,
    string? OsVersion,
    DateTimeOffset OccurredAt,
    /// <summary>Exception type, message and stack trace as one text.</summary>
    string Exception,
    /// <summary>Route the app was showing when it crashed, when known.</summary>
    string? LastScreen)
{
    public const int MaxExceptionLength = 4000;
}

/// <summary>One stored client log, newest first in the administrator's list.</summary>
public sealed record ClientLogDto(
    long Id,
    DateTimeOffset ReceivedAt,
    DateTimeOffset OccurredAt,
    Guid? UserId,
    string? UserName,
    string? EmployeeNumber,
    string AppVersion,
    string? BuildNumber,
    string Platform,
    string? DeviceModel,
    string? OsVersion,
    string? LastScreen,
    string Exception);
