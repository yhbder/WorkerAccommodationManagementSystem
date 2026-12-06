namespace Accommodation.Api.Auth;

/// <summary>Thrown from business logic; turned into an RFC 7807 response by the exception handler.</summary>
public sealed class ApiProblemException(int status, string title, string? detail = null, IDictionary<string, string[]>? errors = null)
    : Exception(title)
{
    public int Status { get; } = status;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public IDictionary<string, string[]>? Errors { get; } = errors;

    public static ApiProblemException Conflict(string title, string? detail = null) => new(StatusCodes.Status409Conflict, title, detail);
    public static ApiProblemException Forbidden(string title, string? detail = null) => new(StatusCodes.Status403Forbidden, title, detail);
    public static ApiProblemException NotFound(string title) => new(StatusCodes.Status404NotFound, title);
    public static ApiProblemException Validation(string field, string message) =>
        new(StatusCodes.Status400BadRequest, "One or more validation errors occurred.", null,
            new Dictionary<string, string[]> { [field] = [message] });
}
