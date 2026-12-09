using System.Globalization;
using Accommodation.Web.Components;
using Accommodation.Web.Services.Api;
using Accommodation.Web.Services.Auth;
using Accommodation.Web.Services.Authorization;
using Accommodation.Web.Services.Hosting;
using Accommodation.Web.Services.Ui;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// --- Options ------------------------------------------------------------------------------------
// appsettings.json has no API address: Development sets localhost, Staging a placeholder, Production its own file.
// Staging and Production refuse the documentation placeholders (*.example.com, *.example.local), so a server
// without Api__BaseUrl stops at startup with the setting's name instead of failing at the first sign-in.
var rejectPlaceholderHosts = builder.Environment.IsStaging() || builder.Environment.IsProduction();
builder.Services.AddOptions<ApiOptions>().BindConfiguration(ApiOptions.Section)
    .Validate(o => Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out _),
        "Api:BaseUrl must be an absolute URL (environment variable Api__BaseUrl, the API's HTTPS address with a trailing slash).")
    .Validate(o => !rejectPlaceholderHosts || !Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var u)
                   || !u.Host.Split('.').Contains("example", StringComparer.OrdinalIgnoreCase),
        $"Api:BaseUrl is still the placeholder address; set the environment variable Api__BaseUrl to the real API address for {builder.Environment.EnvironmentName}.")
    .ValidateOnStart();
builder.Services.AddOptions<WebSessionOptions>().BindConfiguration(WebSessionOptions.Section);
builder.Services.AddOptions<GoogleMapsOptions>().BindConfiguration(GoogleMapsOptions.Section);   // key from user secrets / GoogleMaps__ApiKey, never the repo
builder.Services.AddSingleton(TimeProvider.System);

// --- Data protection: the key ring that protects the auth cookie and antiforgery tokens ------------
// Without DataProtection:KeysPath the keys live in the hosting account's profile (fine for one machine with
// "Load User Profile" on). Point KeysPath at a folder shared by every instance (and restricted to the app's
// account) so cookies survive restarts and are valid on any node.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Accommodation.Web");
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
    // Keys on disk are plain XML unless encrypted. DPAPI (Windows) ties them to this machine and account, which is right
    // for a single node; a farm sharing KeysPath must leave this off and protect the folder with NTFS permissions instead.
    if (OperatingSystem.IsWindows() && builder.Configuration.GetValue("DataProtection:ProtectKeysWithDpapi", true))
        dataProtection.ProtectKeysWithDpapi();
}

// --- Health: /health = process is up; /health/ready = API reachable ----------------------------------
builder.Services.AddHealthChecks().AddCheck<ApiHealthCheck>("api", tags: ["ready"]);

// --- Blazor -------------------------------------------------------------------------------------
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();

// --- Authentication: a cookie carries the JWT claims + a session id; the tokens stay server side -----
// Browsers key cookies by host, not port, so several Development instances on localhost would overwrite each
// other's session cookie and the next full page load (the language switch, F5) would land on /login. In
// Development the cookie name carries the instance's port; production runs one instance per host name.
var cookieName = "cpc.web";
if (builder.Environment.IsDevelopment())
{
    var port = (builder.Configuration["ASPNETCORE_URLS"] ?? builder.Configuration["urls"] ?? "")
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.Port : -1)
        .FirstOrDefault(p => p > 0, -1);
    if (port > 0) cookieName += "." + port;
}
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = cookieName;
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        // Production is HTTPS only (behind a TLS proxy too: ASPNETCORE_FORWARDEDHEADERS_ENABLED restores the scheme).
        o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        o.LoginPath = "/login";
        o.AccessDeniedPath = "/access-denied";
        o.SlidingExpiration = true;
        o.ExpireTimeSpan = TimeSpan.FromHours(Math.Max(1, builder.Configuration.GetValue("Session:IdleHours", 10)));
        o.Events.OnValidatePrincipal = ctx =>
        {
            // A cookie whose server-side session is gone (sign-out elsewhere, idle timeout, restart) is rejected.
            var store = ctx.HttpContext.RequestServices.GetRequiredService<TokenSessionStore>();
            var sid = ctx.Principal?.FindFirst(TokenSessionStore.SessionClaim)?.Value;
            if (!store.Exists(sid)) ctx.RejectPrincipal();
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddScoped<AuthenticationStateProvider, WebAuthStateProvider>();

builder.Services.AddSingleton<TokenSessionStore>();
builder.Services.AddSingleton<TokenRefresher>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<UserSession>();

// --- API clients ----------------------------------------------------------------------------------
// Plain client for login / refresh / logout (no bearer handler).
builder.Services.AddHttpClient(TokenRefresher.PlainClientName, (sp, c) =>
{
    var api = sp.GetRequiredService<IOptions<ApiOptions>>().Value;
    c.BaseAddress = new Uri(api.BaseUrl);
    c.Timeout = TimeSpan.FromSeconds(Math.Clamp(api.TimeoutSeconds, 5, 120));
});
// Per-circuit client: the scoped BearerTokenHandler sees the circuit's session; the primary handler is pooled.
builder.Services.AddScoped<BearerTokenHandler>();
builder.Services.AddScoped(sp =>
{
    var api = sp.GetRequiredService<IOptions<ApiOptions>>().Value;
    var handler = sp.GetRequiredService<BearerTokenHandler>();
    handler.InnerHandler ??= sp.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(TokenRefresher.PlainClientName);
    return new HttpClient(handler, disposeHandler: false)
    {
        BaseAddress = new Uri(api.BaseUrl),
        Timeout = TimeSpan.FromSeconds(Math.Clamp(api.TimeoutSeconds, 5, 120))
    };
});
builder.Services.AddScoped<AccommodationApiClient>();
builder.Services.AddScoped<GoogleMapsKeys>();   // stored key from Settings, else GoogleMaps:ApiKey

// --- UI services ----------------------------------------------------------------------------------
builder.Services.AddScoped<UserPreferences>();
builder.Services.AddScoped<LookupCatalog>();
builder.Services.AddScoped<ToastService>();

// --- Localization: English + Arabic, culture chosen by cookie (set at /culture/set), else Accept-Language ----
builder.Services.AddLocalization();
// The texts come from the database (Setup › Localization); the .resx files are the fallback and the seed.
builder.Services.AddSingleton<LocalizationStore>();
builder.Services.AddHostedService<LocalizationRefresher>();
builder.Services.AddSingleton(typeof(IStringLocalizer<>), typeof(DbStringLocalizer<>));
builder.Services.Configure<RequestLocalizationOptions>(o =>
{
    o.DefaultRequestCulture = new RequestCulture(Localization.Supported[0]);
    o.SupportedCultures = Localization.Supported;
    o.SupportedUICultures = Localization.Supported;
    o.RequestCultureProviders =
    [
        new CookieRequestCultureProvider(),
        new AcceptLanguageHeaderRequestCultureProvider()
    ];
});

var app = builder.Build();

await app.Services.GetRequiredService<LocalizationStore>().EnsureLoadedAsync();   // best effort: the resx texts serve until the API answers

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseRequestLocalization();

app.MapStaticAssets();
app.UseStaticFiles();                       // libman-restored files that are not in the static assets manifest

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();

app.MapWebAuth();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
