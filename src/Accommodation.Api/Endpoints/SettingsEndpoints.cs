using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Settings;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>Company-wide operational settings: which movements need approval, reservation expiry, over-contract policy, contract warning window.</summary>
public static class SettingsEndpoints
{
    public static IEndpointRouteBuilder MapSettings(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/settings").WithTags("Settings");
        g.MapGet("", GetAsync).RequireAuthorization("Settings.View");
        g.MapPut("", UpdateAsync).RequireAuthorization("Settings.Edit");
        g.MapGet("maps", GetMapsAsync).RequireAuthorization();   // any signed-in user: the address card needs the key
        return app;
    }

    private static async Task<IResult> GetAsync(AppDbContext db, CancellationToken ct) =>
        Results.Ok(ToDto(await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SystemSettings.SingletonId, ct) ?? new SystemSettings()));

    private static async Task<IResult> GetMapsAsync(AppDbContext db, CancellationToken ct) =>
        Results.Ok(new GoogleMapsSettingsDto((await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SystemSettings.SingletonId, ct))?.GoogleMapsApiKey));

    private static async Task<IResult> UpdateAsync(SaveSystemSettingsRequest request, HttpContext http, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (request.ReservationExpiryHours is < 1 or > 720)
            throw ApiProblemException.Validation(nameof(request.ReservationExpiryHours), "Reservation expiry must be between 1 and 720 hours.");
        if (request.ContractExpiryWarningDays is < 1 or > 365)
            throw ApiProblemException.Validation(nameof(request.ContractExpiryWarningDays), "The contract warning window must be between 1 and 365 days.");
        if (request.NationalIdExpiryWarningDays is < 1 or > 365)
            throw ApiProblemException.Validation(nameof(request.NationalIdExpiryWarningDays), "The identity expiry warning window must be between 1 and 365 days.");

        var s = await db.SystemSettings.FirstOrDefaultAsync(x => x.Id == SystemSettings.SingletonId, ct);
        if (s is null) { s = new SystemSettings(); db.SystemSettings.Add(s); }
        s.ApproveReservations = request.ApproveReservations;
        s.ApproveCheckIns = request.ApproveCheckIns;
        s.ApproveTransfers = request.ApproveTransfers;
        s.ApproveCheckOuts = request.ApproveCheckOuts;
        s.ApproveMoveOuts = request.ApproveMoveOuts;
        s.ReservationExpiryHours = request.ReservationExpiryHours;
        s.OverContractPolicy = request.OverContractPolicy;
        s.ContractExpiryWarningDays = request.ContractExpiryWarningDays;
        s.NationalIdExpiryWarningDays = request.NationalIdExpiryWarningDays;
        var baseUrl = string.IsNullOrWhiteSpace(request.AccessControlBaseUrl) ? null : request.AccessControlBaseUrl.Trim();
        if (baseUrl is { Length: > 300 } || (baseUrl is not null && !Uri.TryCreate(baseUrl, UriKind.Absolute, out _)))
            throw ApiProblemException.Validation(nameof(request.AccessControlBaseUrl), "Enter an absolute URL such as https://access.vendor.local/api.");
        s.AccessControlMode = request.AccessControlMode;
        s.AccessControlBaseUrl = baseUrl;
        if (request.GoogleMapsApiKey is not null)
        {
            var key = request.GoogleMapsApiKey.Trim();
            if (key.Length > 200 || key.Any(char.IsWhiteSpace)) throw ApiProblemException.Validation(nameof(request.GoogleMapsApiKey), "The Google Maps key is a single token of at most 200 characters.");
            s.GoogleMapsApiKey = key.Length == 0 ? null : key;
        }
        s.UpdatedAt = clock.GetUtcNow();
        s.UpdatedByName = http.User.DisplayName();
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(s));
    }

    private static SystemSettingsDto ToDto(SystemSettings s) =>
        new(s.ApproveReservations, s.ApproveCheckIns, s.ApproveTransfers, s.ApproveCheckOuts, s.ApproveMoveOuts,
            s.ReservationExpiryHours, s.OverContractPolicy, s.ContractExpiryWarningDays, s.UpdatedAt, s.UpdatedByName, s.AccessControlMode, s.AccessControlBaseUrl, s.NationalIdExpiryWarningDays, s.GoogleMapsApiKey);
}
