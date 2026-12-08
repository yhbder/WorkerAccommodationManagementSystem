using System.Text.Json;
using System.Text.Json.Serialization;

namespace Accommodation.Web.Services.Api;

/// <summary>Serializer settings shared with the API: camelCase, enums as strings.</summary>
public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
}

/// <summary>RFC 7807 problem details as the API returns them (incl. validation errors).</summary>
public sealed class ProblemDetailsDto
{
    public string? Type { get; set; }
    public string? Title { get; set; }
    public int? Status { get; set; }
    public string? Detail { get; set; }
    public Dictionary<string, string[]>? Errors { get; set; }
}

/// <summary>
/// Result the UI can act on: 400 -> inline field errors, 403 -> "not allowed", 409 -> the business
/// rule's title verbatim, 0 -> the API could not be reached.
/// </summary>
public sealed record ApiResult<T>(T? Value, int Status, string? Title, string? Detail, IReadOnlyDictionary<string, string[]>? Errors)
{
    public bool Ok => Status is >= 200 and < 300;
    /// <summary>The same outcome without the payload, for callers that only need success or the error.</summary>
    public ApiResult<Unit> AsUnit() => new(default, Status, Title, Detail, Errors);
    public bool IsValidationError => Status == 400 && Errors is { Count: > 0 };
    public bool IsUnauthorized => Status == 401;
    public bool IsForbidden => Status == 403;
    public bool IsNotFound => Status == 404;
    public bool IsConflict => Status == 409;
    public bool IsUnreachable => Status == 0;

    /// <summary>One line the UI can show: the validation messages, or the problem title with its detail.</summary>
    public string? Message =>
        Errors is { Count: > 0 } ? string.Join(" ", Errors.SelectMany(e => e.Value)) :
        string.IsNullOrWhiteSpace(Detail) ? Title : $"{Title}: {Detail}";

    public static ApiResult<T> Unreachable() => new(default, 0, "No connection to the API", null, null);

    public static async Task<ApiResult<T>> FromAsync(HttpResponseMessage response, CancellationToken ct = default)
    {
        if (response.IsSuccessStatusCode)
        {
            if (typeof(T) == typeof(Unit) || response.Content.Headers.ContentLength == 0 || response.StatusCode == System.Net.HttpStatusCode.NoContent)
                return new(default, (int)response.StatusCode, null, null, null);
            var value = await response.Content.ReadFromJsonAsync<T>(ApiJson.Options, ct);
            return new(value, (int)response.StatusCode, null, null, null);
        }

        ProblemDetailsDto? problem = null;
        try { problem = await response.Content.ReadFromJsonAsync<ProblemDetailsDto>(ApiJson.Options, ct); }
        catch { /* not a problem-details body */ }

        return new(default, (int)response.StatusCode,
            problem?.Title ?? response.ReasonPhrase, problem?.Detail, problem?.Errors);
    }
}

/// <summary>Marker for calls that return no body.</summary>
public readonly record struct Unit;
