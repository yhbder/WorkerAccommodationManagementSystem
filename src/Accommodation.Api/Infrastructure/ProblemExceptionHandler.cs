using Accommodation.Api.Auth;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Accommodation.Api.Infrastructure;

/// <summary>Maps <see cref="ApiProblemException"/> to problem+json (400 with errors, 403, 404, 409).</summary>
public sealed class ProblemExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        if (exception is not ApiProblemException ex) return false;

        http.Response.StatusCode = ex.Status;
        ProblemDetails details = ex.Errors is { Count: > 0 }
            ? new HttpValidationProblemDetails(ex.Errors) { Title = ex.Title, Detail = ex.Detail, Status = ex.Status }
            : new ProblemDetails { Title = ex.Title, Detail = ex.Detail, Status = ex.Status };
        details.Instance = http.Request.Path;

        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = exception,
            ProblemDetails = details
        });
    }
}
