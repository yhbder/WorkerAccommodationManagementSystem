namespace Accommodation.Web.Services.Api;

public sealed class ApiOptions
{
    public const string Section = "Api";
    /// <summary>Base address of Accommodation.Api, with a trailing slash.</summary>
    public string BaseUrl { get; set; } = "https://localhost:7201/";
    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class WebSessionOptions
{
    public const string Section = "Session";
    /// <summary>Idle time after which a browser session (cookie + server-side tokens) is dropped.</summary>
    public int IdleHours { get; set; } = 10;
}
