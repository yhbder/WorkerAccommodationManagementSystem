using Accommodation.Web.Services.Auth;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Accommodation.Web.Services.Hosting;

/// <summary>Readiness check: the API behind <c>Api:BaseUrl</c> answers its liveness endpoint.</summary>
public sealed class ApiHealthCheck(IHttpClientFactory factory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var http = factory.CreateClient(TokenRefresher.PlainClientName);
            using var resp = await http.GetAsync("health", ct);
            return resp.IsSuccessStatusCode
                ? HealthCheckResult.Healthy("API reachable.")
                : HealthCheckResult.Unhealthy($"API answered {(int)resp.StatusCode}.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("API not reachable.", ex);
        }
    }
}
