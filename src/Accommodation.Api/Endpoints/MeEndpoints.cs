using Accommodation.Api.Auth;
using Accommodation.Contracts;
using Accommodation.Contracts.Auth;

namespace Accommodation.Api.Endpoints;

public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMe(this IEndpointRouteBuilder app)
    {
        app.MapGet("api/me", (HttpContext http) =>
        {
            var u = http.User;
            return Results.Ok(new UserProfileDto(
                u.UserId().ToString(),
                u.DisplayName(),
                u.FindFirst("email")?.Value,
                u.FindAll(AppClaimTypes.Role).Select(c => c.Value).ToList(),
                u.FindAll(AppClaimTypes.Permission).Select(c => c.Value).ToList(),
                u.Buildings(),
                u.CanViewSensitive()));
        })
        .WithTags("Me").RequireAuthorization()
        .WithSummary("The signed-in user's profile as seen through the token.");
        return app;
    }
}
