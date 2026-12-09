namespace Accommodation.Api.Data.Seeding;

public sealed class SeedOptions
{
    public const string Section = "Seed";
    /// <summary>Run the seeder at startup (always on in Development).</summary>
    public bool Enabled { get; set; }
    /// <summary>Create the demo site/buildings/beds/workers/maintenance when the database is empty.</summary>
    public bool DemoData { get; set; }
    /// <summary>Test accounts; passwords are only applied when the user is first created.</summary>
    public List<SeedUser> Users { get; set; } = [];
}

public sealed class SeedUser
{
    public string EmployeeNumber { get; set; } = "";
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    /// <summary>The name in Arabic letters, optional.</summary>
    public string? FullNameAr { get; set; }
    private string _password = "";
    /// <summary>Trimmed on set: a CRLF piped into <c>dotnet user-secrets set</c> must not become part of the password.</summary>
    public string Password { get => _password; set => _password = value?.Trim() ?? ""; }
    public string[] Roles { get; set; } = [];
    /// <summary>Building codes; ignored when AllBuildings is true.</summary>
    public string[] Buildings { get; set; } = [];
    public bool AllBuildings { get; set; }
    public bool MfaRequired { get; set; }
}
