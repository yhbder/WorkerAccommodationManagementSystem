using Accommodation.Mobile.Services.Api;
using Accommodation.Mobile.Services.Auth;
using Accommodation.Mobile.Services.Authorization;
using Accommodation.Mobile.Services.Data;
using Accommodation.Mobile.Services.Device;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using ZXing.Net.Maui.Controls;

namespace Accommodation.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseBarcodeReader()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        builder.Services.AddMauiBlazorWebView();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        // --- MAUI pages (resolved through DI so they can take services) ---
        builder.Services.AddTransient<MainPage>();

        // --- Device essentials -------------------------------------------
        builder.Services.AddSingleton(SecureStorage.Default);
        builder.Services.AddSingleton(Preferences.Default);
        builder.Services.AddSingleton(Connectivity.Current);

        // --- Backend API ---------------------------------------------------
        // Which server: Development / Staging / Production, chosen in Preferences (picker on the sign-in page),
        // default from the build. Both clients take their base from ApiEnvironmentService at creation and
        // ApiBaseAddressHandler re-targets every request when the choice changes afterwards.
        builder.Services.AddSingleton<ApiEnvironmentService>();
        builder.Services.AddTransient<ApiBaseAddressHandler>();
        builder.Services.AddSingleton<ApiReachability>();      // "did the server answer?" for the offline strip and the lists
        builder.Services.AddTransient<ReachabilityHandler>();
        builder.Services.AddSingleton<ITokenStore, SecureTokenStore>();
        builder.Services.AddSingleton<AuthSession>();
        builder.Services.AddTransient<AuthHeaderHandler>();
        builder.Services.AddHttpClient<AccommodationApiClient>((sp, c) =>
            {
                c.BaseAddress = sp.GetRequiredService<ApiEnvironmentService>().BaseAddress;
                c.Timeout = TimeSpan.FromSeconds(30);
            })
            .ConfigurePrimaryHttpMessageHandler(CreatePrimaryHandler)
            .AddHttpMessageHandler<ReachabilityHandler>()
            .AddHttpMessageHandler<ApiBaseAddressHandler>()
            .AddHttpMessageHandler<AuthHeaderHandler>();
        // Plain client used by the auth flow itself (login / refresh) - no bearer handler.
        builder.Services.AddHttpClient(ApiAccountService.AuthClientName, (sp, c) =>
            {
                c.BaseAddress = sp.GetRequiredService<ApiEnvironmentService>().BaseAddress;
                c.Timeout = TimeSpan.FromSeconds(15);     // sign-in should fail fast when the API is unreachable
            })
            .ConfigurePrimaryHttpMessageHandler(CreatePrimaryHandler)
            .AddHttpMessageHandler<ReachabilityHandler>()
            .AddHttpMessageHandler<ApiBaseAddressHandler>();

        // --- Auth & authorization (no server middleware in Hybrid) ----------
        builder.Services.AddAuthorizationCore();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddScoped<AuthenticationStateProvider, MauiAuthStateProvider>();
        builder.Services.AddScoped<IAccountService, ApiAccountService>();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();

        // --- Localization --------------------------------------------------
        builder.Services.AddLocalization();
        builder.Services.AddSingleton<CultureService>();
        builder.Services.AddSingleton<TranslationStore>();     // the office-edited texts (Setup › Localization), cached for offline
        builder.Services.AddSingleton(typeof(IStringLocalizer<>), typeof(ServerStringLocalizer<>));

        // --- Offline data (LocalDb is also what ApiEnvironmentService wipes on a server switch) ---
        builder.Services.AddSingleton<LocalDb>();
        builder.Services.AddSingleton<SyncQueue>();
        builder.Services.AddSingleton<InventoryStore>();
        builder.Services.AddSingleton<JsonCache>();
        builder.Services.AddSingleton<MaintenanceStore>();
        builder.Services.AddSingleton<LookupStore>();          // office-managed lists (categories, room types), cached for offline names
        builder.Services.AddSingleton<GoogleMapsKeys>();      // the Google Maps key the office stores under Settings, read from the API and cached
        builder.Services.AddSingleton<PreventiveStore>();

        // --- UI / device services ---------------------------------------------
        builder.Services.AddSingleton<BackButtonBridge>();
        builder.Services.AddSingleton<ToastService>();
        builder.Services.AddSingleton<ScanService>();
        builder.Services.AddSingleton<PhotoService>();
        builder.Services.AddScoped<ThemeService>();
        builder.Services.AddScoped<ViewportService>();

        // --- Crash capture and version gate (docs/mobile-distribution.md section 5) -------------
        // CrashReporter writes a file per unhandled exception and posts pending files on the next signed-in start;
        // AppVersionService asks api/public/app-version at start and after a server switch (Routes.razor).
        builder.Services.AddSingleton<CrashReporter>();
        builder.Services.AddSingleton<AppVersionService>();

        var app = builder.Build();
        app.Services.GetRequiredService<CrashReporter>().Install();
        return app;
    }

    /// <summary>
    /// Debug builds on Android/iOS talk to the developer machine's ASP.NET Core dev certificate
    /// (https://10.0.2.2:7201 from the emulator), which the device cannot trust. Accept any server
    /// certificate in Debug only; Release builds keep full validation.
    /// </summary>
    private static HttpMessageHandler CreatePrimaryHandler()
    {
#if DEBUG && (ANDROID || IOS)
        return new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
        };
#else
        return new HttpClientHandler();
#endif
    }
}
