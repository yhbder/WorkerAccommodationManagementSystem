using System.Text.Json;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Replays the stored response when the same user resends the same Idempotency-Key, so the
/// mobile sync queue can retry after a timeout without creating duplicates. Only successful
/// (2xx) responses are stored; a failed attempt may legitimately be retried.
/// </summary>
public sealed class IdempotencyFilter(AppDbContext db, IOptions<JsonOptions> json, TimeProvider clock, ILogger<IdempotencyFilter> log)
    : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var key = http.Request.Headers[HeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(key)) return await next(context);
        if (key.Length > 100) throw ApiProblemException.Validation(HeaderName, "Idempotency-Key must be at most 100 characters.");

        var userId = http.User.UserId();
        var route = http.Request.Path.ToString();
        var ct = http.RequestAborted;

        var stored = await db.ProcessedIdempotencyKeys.AsNoTracking()
            .FirstOrDefaultAsync(k => k.Key == key && k.UserId == userId, ct);
        if (stored is not null)
        {
            if (!string.Equals(stored.Route, route, StringComparison.OrdinalIgnoreCase))
                throw ApiProblemException.Conflict("Idempotency-Key reused", "This key was already used for a different operation.");
            http.Response.Headers["Idempotent-Replayed"] = "true";
            return stored.ResponseBody is null
                ? Results.StatusCode(stored.StatusCode)
                : Results.Content(stored.ResponseBody, "application/json", statusCode: stored.StatusCode);
        }

        var result = await next(context);

        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
        if (status is < 200 or >= 300) return result;

        var body = result is IValueHttpResult { Value: not null } v
            ? JsonSerializer.Serialize(v.Value, v.Value.GetType(), json.Value.SerializerOptions)
            : null;

        // A plain INSERT, not SaveChanges: the handler may have hung untracked instances on the entities it
        // returned (a building for the response DTO), and SaveChanges here would detect them as modified and
        // rewrite whole rows. Under load that put every write in a building behind one row lock.
        // The handler's work is committed by now, so the key is stored even if the client has given up (the request's
        // token is not passed): a client that timed out is exactly the one that will retry with this key.
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO [ProcessedIdempotencyKeys] ([Key], [UserId], [Route], [StatusCode], [ResponseBody], [CreatedAt]) VALUES ({key}, {userId}, {route}, {status}, {body}, {clock.GetUtcNow()})", CancellationToken.None);
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            // A concurrent retry stored the same key first; the handler already ran, return its result.
            log.LogWarning(ex, "Idempotency key {Key} was stored concurrently", key);
        }
        catch (SqlException ex)
        {
            // As before the INSERT replaced SaveChanges: the work succeeded, so the caller gets its result rather
            // than an error that would make it retry a write that is already done.
            log.LogError(ex, "Idempotency key {Key} could not be stored", key);
        }
        return result;
    }
}

public static class IdempotencyExtensions
{
    public static RouteHandlerBuilder WithIdempotency(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<IdempotencyFilter>();
}
