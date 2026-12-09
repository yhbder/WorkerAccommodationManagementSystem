using System.Text.Json.Serialization;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Data.Seeding;
using Accommodation.Api.Endpoints;
using Accommodation.Api.Infrastructure;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Accommodation.Api.Reports;
using Accommodation.Api.Reports.Builders;
using Accommodation.Api.Reports.Renderers;
using Accommodation.Contracts;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

// --- Staging and Production: refuse to start without the settings that come from the host ------------------
// appsettings.json carries no connection string and a relative attachment folder, so a server that forgot an
// environment variable stops here with the setting's name instead of failing later or writing into the site folder.
// Development and the integration tests ("Testing") supply their own values and skip this.
if (builder.Environment.IsStaging() || builder.Environment.IsProduction())
{
    var cfg = builder.Configuration;
    var env = builder.Environment.EnvironmentName;
    var missing = new List<string>();
    if (string.IsNullOrWhiteSpace(cfg.GetConnectionString("Default")))
        missing.Add("ConnectionStrings:Default (environment variable ConnectionStrings__Default)");
    if (string.IsNullOrWhiteSpace(cfg["Jwt:SigningKey"]))
        missing.Add("Jwt:SigningKey (environment variable Jwt__SigningKey, random, at least 32 characters)");
    if (!Path.IsPathRooted(cfg["Attachments:RootPath"] ?? ""))
        missing.Add("Attachments:RootPath (an absolute folder outside the site, environment variable Attachments__RootPath)");
    if (!IsRealUrl(cfg["Notifications:WebBaseUrl"]))
        missing.Add("Notifications:WebBaseUrl (the office web app's public address, environment variable Notifications__WebBaseUrl)");
    if (missing.Count > 0)
        throw new InvalidOperationException($"The {env} environment needs these settings: {string.Join("; ", missing)}.");

    if (builder.Environment.IsProduction())
    {
        if (cfg.GetValue<bool>("Seed:DemoData"))
            throw new InvalidOperationException("Seed:DemoData must be false in Production: demo buildings, beds and workers would be created. Demo data belongs to Staging.");
        if (cfg.GetValue<bool>("Auth:MfaAcceptAnyCode"))
            throw new InvalidOperationException("Auth:MfaAcceptAnyCode must be false in Production: any 6-digit code would complete administrator MFA.");
    }
}

// An absolute http(s) address that is not one of the documentation placeholders (*.example.com, *.example.local).
static bool IsRealUrl(string? value) =>
    Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
    && !uri.Host.Split('.').Contains("example", StringComparer.OrdinalIgnoreCase);

// --- JSON: camelCase + enums as strings, same as the clients' ApiJson.Options -----------------
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// --- Problem details (RFC 7807) for every non-success response ---------------------------------
builder.Services.AddProblemDetails(o =>
{
    // The integration tests see no server log, so a 500 there carries the exception in its body. Never elsewhere.
    if (builder.Environment.IsEnvironment("Testing"))
        o.CustomizeProblemDetails = ctx => { if (ctx.Exception is { } ex) ctx.ProblemDetails.Detail = ex.ToString(); };
});
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();

// --- Data ---------------------------------------------------------------------------------------
builder.Services.AddScoped<AuditInterceptor>();          // CreatedBy/ModifiedBy stamps + audit trail rows on SaveChanges
builder.Services.AddScoped<AuditLog>();
builder.Services.AddDbContext<AppDbContext>((sp, o) =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Default")
                   ?? throw new InvalidOperationException("ConnectionStrings:Default is missing."),
        sql => sql.EnableRetryOnFailure())
     // Movements and imports run in explicit transactions; MARS disables savepoints, which they do not need.
     .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.SqlServerEventId.SavepointsDisabledBecauseOfMARS))
     // The isolation reset keeps a serializable import from leaving SERIALIZABLE on a pooled connection.
     .AddInterceptors(sp.GetRequiredService<AuditInterceptor>(), new IsolationResetInterceptor()));
builder.Services.AddOptions<DatabaseOptions>().BindConfiguration(DatabaseOptions.Section);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();

// --- Health: /health = process is up; /health/ready = database reachable --------------------------
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

// --- Auth ---------------------------------------------------------------------------------------
builder.Services.AddOptions<Accommodation.Api.Auth.AuthOptions>().BindConfiguration(Accommodation.Api.Auth.AuthOptions.Section);
builder.Services.AddOptions<JwtOptions>().BindConfiguration(JwtOptions.Section)
    .Validate(o => o.SigningKey.Length >= 32, "Jwt:SigningKey must be at least 32 characters.").ValidateOnStart();
builder.Services.AddScoped<TokenService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<BuildingScope>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
// Bearer settings come from JwtOptions at runtime (not read eagerly here), so configuration added late,
// e.g. by the integration test host, is honoured and the key is validated once by ValidateOnStart.
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<Microsoft.Extensions.Options.IOptions<JwtOptions>>((o, jwtOptions) =>
    {
        var jwt = jwtOptions.Value;
        o.MapInboundClaims = false;                     // keep "sub", "name", "role" as issued
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(jwt.SigningKey)),
            NameClaimType = AppClaimTypes.Name,
            RoleClaimType = AppClaimTypes.Role,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization(o =>
    // Administrators only (the Administrator role carries the "*" permission claim): the field app's crash reports.
    o.AddPolicy(ClientLogEndpoints.AdminPolicy, p => p.RequireAuthenticatedUser().RequireClaim(AppClaimTypes.Permission, AppClaimTypes.Wildcard)));
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();

// --- Attachments --------------------------------------------------------------------------------
builder.Services.AddOptions<AttachmentOptions>().BindConfiguration(AttachmentOptions.Section);

// --- Public QR form: anonymous, rate limited per client address ------------------------------
builder.Services.AddOptions<PublicFormOptions>().BindConfiguration(PublicFormOptions.Section);
// --- Field app version gate (GET api/public/app-version, same rate limit) and crash reports (POST api/client-logs) ---
builder.Services.AddOptions<MobileAppOptions>().BindConfiguration(MobileAppOptions.Section);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(PublicEndpoints.RateLimitPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<PublicFormOptions>>().Value.RequestsPerMinute),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    // Sign-in endpoints: a sliding window per client address against password guessing and code or token brute force.
    o.AddPolicy(Accommodation.Api.Endpoints.AuthEndpoints.RateLimitPolicy, ctx => RateLimitPartition.GetSlidingWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<Accommodation.Api.Auth.AuthOptions>>().Value.RequestsPerMinute),
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
            QueueLimit = 0
        }));
    o.OnRejected = (ctx, _) =>
    {
        ctx.HttpContext.Response.Headers.RetryAfter = "60";
        return ValueTask.CompletedTask;
    };
});
builder.Services.AddSingleton<AttachmentStorage>();

// --- Reports (PDFsharp/MigraDoc + ClosedXML, both MIT; no DevExpress) --------------------------
builder.Services.AddScoped<ReportCatalog>();
builder.Services.AddScoped<IReportBuilder, OccupancyReportBuilder>();
builder.Services.AddScoped<IReportBuilder, MaintenanceReportBuilder>();
builder.Services.AddScoped<IReportBuilder, InventoryDiscrepanciesReportBuilder>();
builder.Services.AddScoped<IReportBuilder, WorkersReportBuilder>();
builder.Services.AddScoped<IReportBuilder, PreventiveMaintenanceReportBuilder>();
builder.Services.AddScoped<IReportBuilder, MovementsReportBuilder>();
builder.Services.AddScoped<IReportBuilder, AccommodationHistoryReportBuilder>();
builder.Services.AddScoped<IReportBuilder, ContractsReportBuilder>();
builder.Services.AddScoped<IReportBuilder, ExpectedCheckOutsReportBuilder>();
builder.Services.AddScoped<IReportBuilder, AssetsReportBuilder>();
builder.Services.AddScoped<IReportBuilder, AccessControlDailyReportBuilder>();
builder.Services.AddSingleton<IReportRenderer, PdfRenderer>();
builder.Services.AddSingleton<IReportRenderer, XlsxRenderer>();
builder.Services.AddSingleton<IReportRenderer, CsvRenderer>();

// --- Seeding ------------------------------------------------------------------------------------
builder.Services.AddOptions<SeedOptions>().BindConfiguration(SeedOptions.Section);
builder.Services.AddScoped<DbSeeder>();
builder.Services.AddScoped<LocalizationSeeder>();
builder.Services.AddScoped<ReportTexts>();   // the inquiry exports print the office app's texts in the user's language
builder.Services.AddHostedService<PreventiveMaintenanceScheduler>();   // hourly: materialise missing preventive occurrences
builder.Services.AddScoped<ContractService>();
builder.Services.AddScoped<LookupService>();
builder.Services.AddScoped<MovementService>();
builder.Services.AddScoped<Accommodation.Api.Infrastructure.Import.ImportService>();
builder.Services.AddHostedService<MovementScheduler>();              // every 10 min: expire reservations; daily: refresh contract summaries

// --- Data protection: protects the SMTP password at rest (Setup > Email account). Same KeysPath rules as the Web app. ----
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Accommodation.Api");
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
    if (OperatingSystem.IsWindows() && builder.Configuration.GetValue("DataProtection:ProtectKeysWithDpapi", true))
        dataProtection.ProtectKeysWithDpapi();
}

// --- Notifications: event catalogue + per-event setup, in-app rows, e-mail outbox, sweeps and scheduled report delivery ----
builder.Services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.Section);
builder.Services.AddOptions<NotificationOptions>().BindConfiguration(NotificationOptions.Section);
builder.Services.AddSingleton<EmailAccountResolver>();                 // saved account (password unprotected on demand) or appsettings fallback
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<EmailOutbox>();                              // every outgoing mail is a row first; the dispatcher drains it
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<INotificationService>(sp => sp.GetRequiredService<NotificationService>());
builder.Services.AddScoped<ReportScheduleRunner>();
builder.Services.AddSingleton<NotificationDispatcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<NotificationDispatcher>());   // every minute: sweeps, e-mails, due schedules

// --- Access control: vendor API behind IAccessControlProvider, command log with retries, manual fallback ----
builder.Services.AddOptions<AccessControlOptions>().BindConfiguration(AccessControlOptions.Section);
builder.Services.AddHttpClient(HttpAccessControlProvider.ClientName);
builder.Services.AddSingleton<StubAccessControlProvider>();
builder.Services.AddTransient<HttpAccessControlProvider>();
builder.Services.AddScoped<AccessControlService>();
builder.Services.AddSingleton<AccessControlDispatcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AccessControlDispatcher>());   // every minute: send commands; daily: expiry revokes + reconciliation

// --- OpenAPI / Swagger --------------------------------------------------------------------------
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "CPC Workers' Accommodation API", Version = "v1" });
    o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste the accessToken returned by POST api/auth/login."
    });
    o.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", doc)] = []
    });
});

var app = builder.Build();

// --- Database: migrate (unless Database:MigrateOnStartup is off) + seed (Development, or Seed:Enabled) ----
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var dbOptions = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseOptions>>().Value;
    if (dbOptions.MigrateOnStartup)
    {
        await db.Database.MigrateAsync();
    }
    else
    {
        // Schema changes are rolled out separately; never run against a database that is behind the code.
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        if (pending.Count > 0)
            throw new InvalidOperationException(
                $"{pending.Count} database migration(s) pending ({pending[0]} ...). Apply them before starting, or set Database:MigrateOnStartup=true.");
    }

    var seedOptions = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<SeedOptions>>().Value;
    // Production refuses both at the top of this file; Staging seeds demo data on purpose.
    if (seedOptions.DemoData && !app.Environment.IsDevelopment() && !app.Environment.IsStaging())
        app.Logger.LogWarning("Seed:DemoData is on outside Development: demo site, buildings, beds and workers will be created in an empty database.");
    if (app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Accommodation.Api.Auth.AuthOptions>>().Value.MfaAcceptAnyCode && !app.Environment.IsDevelopment())
        app.Logger.LogWarning("Auth:MfaAcceptAnyCode is on outside Development: any 6-digit code completes administrator MFA. Turn it off for production.");
    if (seedOptions.Enabled || app.Environment.IsDevelopment())
        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
    await scope.ServiceProvider.GetRequiredService<LocalizationSeeder>().SeedAsync();   // every environment: the apps read their texts from here
}

app.UseExceptionHandler();
app.UseStatusCodePages();                               // problem+json for 401/403/404 without a body

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "Accommodation API v1"));
}

app.UseHttpsRedirection();

// Names come back in the language the client asked for (Accept-Language: ar → Arabic names where entered). Only the UI
// culture follows the header; the thread culture stays English so query-string numbers and dates parse as before.
app.UseRequestLocalization(o =>
{
    o.SetDefaultCulture("en").AddSupportedCultures("en").AddSupportedUICultures("en", "ar");
    o.RequestCultureProviders = [new Microsoft.AspNetCore.Localization.AcceptLanguageHeaderRequestCultureProvider()];
    o.FallBackToParentUICultures = true;
    o.ApplyCurrentCultureToResponseHeaders = true;
});
app.UseRateLimiter();

// Public attachment folder (photos). Directory is created on first start.
var storage = app.Services.GetRequiredService<AttachmentStorage>();
Directory.CreateDirectory(storage.RootFullPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(storage.RootFullPath),
    RequestPath = storage.RequestPath
});

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
// Liveness runs no checks (the process answers); readiness runs the "ready" checks (database).
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();

app.MapAuth();
app.MapMe();
app.MapInventory();
app.MapMaintenance();
app.MapAssets();
app.MapPreventiveMaintenance();
app.MapAttachments();
app.MapDashboard();
app.MapReports();
app.MapInquiries();
app.MapReportSchedules();
app.MapNotifications();
app.MapAccessControl();
app.MapAdminUsers();
app.MapAdminRoles();
app.MapWorkerAdmin();
app.MapImport();
app.MapEstate();
app.MapWorkerDocuments();
app.MapAudit();
app.MapMovements();
app.MapContracts();
app.MapSettings();
app.MapEmailSettings();
app.MapNotificationSetup();
app.MapSetup();
app.MapLocalization();
app.MapPublic();
app.MapClientLogs();

app.Run();

/// <summary>Lets the integration tests reference the entry point through WebApplicationFactory&lt;Program&gt;.</summary>
public partial class Program;
