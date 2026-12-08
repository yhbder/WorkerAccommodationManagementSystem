using Accommodation.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Accommodation.Api.Tests;

/// <summary>
/// Boots the real API in-process against its own LocalDB database (CpcAccommodation_Tests), which is dropped
/// before the host starts so every run begins from the migrations and the seeder. Configuration that the
/// repo keeps out of appsettings (signing key, seed passwords) is supplied here with test-only values.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Overridable so two test runs on one machine (a review next to a feature branch) never share a database.</summary>
    public static readonly string DatabaseName = Environment.GetEnvironmentVariable("ACCOMMODATION_TEST_DB") is { Length: > 0 } name ? name : "CpcAccommodation_Tests";
    public static readonly string ConnectionString =
        $"Server=(localdb)\\MSSQLLocalDB;Database={DatabaseName};Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True";

    public string AttachmentsRoot { get; } = Path.Combine(Path.GetTempPath(), "cpc-api-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = ConnectionString,
                ["Jwt:SigningKey"] = "integration-tests-only-signing-key-0123456789-ABCDEFGHIJKLMNOPQRSTUVWXYZ",
                ["Jwt:AccessTokenMinutes"] = "30",
                ["Attachments:RootPath"] = AttachmentsRoot,
                ["Seed:Enabled"] = "true",
                ["Seed:DemoData"] = "true",
                ["PublicForm:RequestsPerMinute"] = "1000",
                ["Notifications:DispatcherEnabled"] = "false",
                ["AccessControl:DispatcherEnabled"] = "false",
                ["AccessControl:UseStub"] = "true",
                ["Email:PickupDirectory"] = Path.Combine(AttachmentsRoot, "mail"),
                ["Auth:MfaAcceptAnyCode"] = "false",
                ["Auth:MfaCodeMinutes"] = "10",
                ["Auth:RequestsPerMinute"] = "100000",        // the suite signs in hundreds of times from one address; SecurityTests lowers it on its own host
                ["Auth:LockoutAttempts"] = "5",
                ["Notifications:WebBaseUrl"] = "https://web.test.local",
                ["Logging:LogLevel:Default"] = "Warning"
            };
            for (var i = 0; i < TestUsers.All.Length; i++)
            {
                var u = TestUsers.All[i];
                settings[$"Seed:Users:{i}:EmployeeNumber"] = u.EmployeeNumber;
                settings[$"Seed:Users:{i}:Email"] = u.Email;
                settings[$"Seed:Users:{i}:FullName"] = u.FullName;
                settings[$"Seed:Users:{i}:Password"] = u.Password;
                settings[$"Seed:Users:{i}:AllBuildings"] = u.AllBuildings ? "true" : "false";
                settings[$"Seed:Users:{i}:MfaRequired"] = u.MfaRequired ? "true" : "false";
                for (var r = 0; r < u.Roles.Length; r++) settings[$"Seed:Users:{i}:Roles:{r}"] = u.Roles[r];
                for (var b = 0; b < u.Buildings.Length; b++) settings[$"Seed:Users:{i}:Buildings:{b}"] = u.Buildings[b];
            }
            cfg.AddInMemoryCollection(settings);
        });
    }

    private static bool _databaseDropped;

    /// <summary>The database is dropped once per test process; a derived factory (WithWebHostBuilder) reuses it.</summary>
    protected override IHost CreateHost(IHostBuilder builder)
    {
        if (!_databaseDropped)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options;
            using (var db = new AppDbContext(options)) db.Database.EnsureDeleted();
            _databaseDropped = true;
        }
        return base.CreateHost(builder);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) try { Directory.Delete(AttachmentsRoot, recursive: true); } catch { /* temp folder */ }
    }
}

public sealed record TestUser(string EmployeeNumber, string Email, string FullName, string Password, string[] Roles, string[] Buildings, bool AllBuildings = false, bool MfaRequired = false);

/// <summary>Test-only accounts; passwords exist only in this test code and the throw-away test database.</summary>
public static class TestUsers
{
    public static readonly TestUser Admin = new("EMP0001", "admin@test.local", "Test Administrator", "Test-Admin-Pass-1", ["Administrator"], [], AllBuildings: true, MfaRequired: true);
    public static readonly TestUser Ali = new("EMP1001", "ali@test.local", "Ali Hassan", "Test-Tech-Pass-1", ["Technician"], ["B1", "B2"]);
    public static readonly TestUser Sami = new("EMP1002", "sami@test.local", "Sami Noor", "Test-Tech-Pass-2", ["Technician"], ["B1"]);
    public static readonly TestUser Noor = new("EMP2001", "noor@test.local", "Noor Khalid", "Test-Clerk-Pass-1", ["Inventory Clerk"], ["B1", "B2"]);
    public static readonly TestUser Faisal = new("EMP3001", "faisal@test.local", "Faisal Omar", "Test-Manager-Pass-1", ["Camp Manager"], [], AllBuildings: true);
    public static readonly TestUser[] All = [Admin, Ali, Sami, Noor, Faisal];
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    /// <summary>All API tests share one host and one database, so they run serially.</summary>
    public const string Name = "api";
}
