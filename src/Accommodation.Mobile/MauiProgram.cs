using Accommodation.Mobile.Services.Api;
using Accommodation.Mobile.Services.Auth;
using Accommodation.Mobile.Services.Authorization;
using Accommodation.Mobile.Services.Data;
using Accommodation.Mobile.Services.Device;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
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
        builder.Services.AddSingleton<ITokenStore, SecureTokenStore>();
        builder.Services.AddSingleton<AuthSession>();
        builder.Services.AddTransient<AuthHeaderHandler>();
        builder.Services.AddHttpClient<AccommodationApiClient>(c =>
            {
                c.BaseAddress = new Uri(AppConfig.ApiBaseUrl);
                c.Timeout = TimeSpan.FromSeconds(30);
            })
            .AddHttpMessageHandler<AuthHeaderHandler>();
        // Plain client used by the auth flow itself (login / refresh) - no bearer handler.
        builder.Services.AddHttpClient(ApiAccountService.AuthClientName, c =>
        {
            c.BaseAddress = new Uri(AppConfig.ApiBaseUrl);
            c.Timeout = TimeSpan.FromSeconds(15);     // sign-in should fail fast when the API is unreachable
        });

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

        // --- Offline data ---------------------------------------------------
        builder.Services.AddSingleton<LocalDb>();
        builder.Services.AddSingleton<SyncQueue>();
        builder.Services.AddSingleton<InventoryStore>();

        // --- UI / device services ---------------------------------------------
        builder.Services.AddSingleton<BackButtonService>();
        builder.Services.AddSingleton<ToastService>();
        builder.Services.AddSingleton<ScanService>();
        builder.Services.AddSingleton<PhotoService>();
        builder.Services.AddScoped<ThemeService>();
        builder.Services.AddScoped<ViewportService>();

        return builder.Build();
    }
}
