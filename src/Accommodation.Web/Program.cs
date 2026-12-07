using System.Globalization;
using Accommodation.Web.Components;
using Accommodation.Web.Services.Api;
using Accommodation.Web.Services.Auth;
using Accommodation.Web.Services.Authorization;
using Accommodation.Web.Services.Ui;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// --- Options ------------------------------------------------------------------------------------
builder.Services.AddOptions<ApiOptions>().BindConfiguration(ApiOptions.Section)
    .Validate(o => Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out _), "Api:BaseUrl must be an absolute URL.").ValidateOnStart();
builder.Services.AddOptions<WebSessionOptions>().BindConfiguration(WebSessionOptions.Section);
builder.Services.AddSingleton(TimeProvider.System);

// --- Blazor -------------------------------------------------------------------------------------
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();

// --- Authentication: a cookie carries the JWT claims + a session id; the tokens stay server side -----
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "cpc.web";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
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

// --- UI services ----------------------------------------------------------------------------------
builder.Services.AddScoped<UserPreferences>();
builder.Services.AddScoped<ToastService>();

// --- Localization: English + Arabic, culture chosen by cookie (set at /culture/set), else Accept-Language ----
builder.Services.AddLocalization();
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

app.MapWebAuth();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
