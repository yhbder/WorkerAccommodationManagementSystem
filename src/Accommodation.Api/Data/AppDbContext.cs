using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Building> Buildings => Set<Building>();
    public DbSet<Floor> Floors => Set<Floor>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Bed> Beds => Set<Bed>();
    public DbSet<Employer> Employers => Set<Employer>();
    public DbSet<EmployerContact> EmployerContacts => Set<EmployerContact>();
    public DbSet<Worker> Workers => Set<Worker>();
    public DbSet<MaintenanceRequest> MaintenanceRequests => Set<MaintenanceRequest>();
    public DbSet<MaintenanceEvent> MaintenanceEvents => Set<MaintenanceEvent>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ReportSchedule> ReportSchedules => Set<ReportSchedule>();
    public DbSet<AccessGroup> AccessGroups => Set<AccessGroup>();
    public DbSet<AccessCommand> AccessCommands => Set<AccessCommand>();
    public DbSet<PreventivePlan> PreventivePlans => Set<PreventivePlan>();
    public DbSet<PreventiveOccurrence> PreventiveOccurrences => Set<PreventiveOccurrence>();
    public DbSet<InventoryReport> InventoryReports => Set<InventoryReport>();
    public DbSet<InventoryReportLine> InventoryReportLines => Set<InventoryReportLine>();
    public DbSet<EmployerContract> EmployerContracts => Set<EmployerContract>();
    public DbSet<ContractRoom> ContractRooms => Set<ContractRoom>();
    public DbSet<Movement> Movements => Set<Movement>();
    public DbSet<SystemSettings> SystemSettings => Set<SystemSettings>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UserBuilding> UserBuildings => Set<UserBuilding>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<ProcessedIdempotencyKey> ProcessedIdempotencyKeys => Set<ProcessedIdempotencyKey>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<ClientLog> ClientLogs => Set<ClientLog>();
    public DbSet<LookupItem> LookupItems => Set<LookupItem>();
    public DbSet<LocalizationResource> LocalizationResources => Set<LocalizationResource>();
    public DbSet<EmailAccountSettings> EmailAccountSettings => Set<EmailAccountSettings>();
    public DbSet<EmailOutboxMessage> EmailOutbox => Set<EmailOutboxMessage>();
    public DbSet<NotificationEventSetting> NotificationEventSettings => Set<NotificationEventSetting>();
    public DbSet<UserNotificationPreference> UserNotificationPreferences => Set<UserNotificationPreference>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Enums are stored as strings so the data is readable in SQL and stable across reordering.
        foreach (var entity in b.Model.GetEntityTypes())
            foreach (var prop in entity.GetProperties())
            {
                var t = Nullable.GetUnderlyingType(prop.ClrType) ?? prop.ClrType;
                if (t.IsEnum) prop.SetProviderClrType(typeof(string));
            }

        b.Entity<Site>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.NameAr).HasMaxLength(200);
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<Building>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.NameAr).HasMaxLength(200);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasOne(x => x.Site).WithMany(x => x.Buildings).HasForeignKey(x => x.SiteId);
        });

        b.Entity<Floor>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.NameAr).HasMaxLength(100);
            e.HasIndex(x => new { x.BuildingId, x.Number }).IsUnique();
            e.HasOne(x => x.Building).WithMany(x => x.Floors).HasForeignKey(x => x.BuildingId);
        });

        b.Entity<Room>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.QrToken).HasMaxLength(64);
            e.HasIndex(x => x.QrToken).IsUnique();
            e.HasIndex(x => new { x.BuildingId, x.Number }).IsUnique();
            e.HasOne(x => x.Floor).WithMany(x => x.Rooms).HasForeignKey(x => x.FloorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Building).WithMany(x => x.Rooms).HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Bed>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(30);
            e.HasIndex(x => new { x.RoomId, x.Code }).IsUnique();
            e.HasIndex(x => x.WorkerId).IsUnique().HasFilter("[WorkerId] IS NOT NULL");
            e.HasOne(x => x.Room).WithMany(x => x.Beds).HasForeignKey(x => x.RoomId);
            e.HasOne(x => x.Worker).WithOne().HasForeignKey<Bed>(x => x.WorkerId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.ReservedForWorker).WithMany().HasForeignKey(x => x.ReservedForWorkerId).OnDelete(DeleteBehavior.ClientSetNull);
            e.HasIndex(x => x.ReservedUntil).HasFilter("[ReservedUntil] IS NOT NULL");
        });

        b.Entity<Employer>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.NameAr).HasMaxLength(200);
            e.Property(x => x.ContactName).HasMaxLength(200);
            e.Property(x => x.ContactPhone).HasMaxLength(30);
            e.Property(x => x.ContactEmail).HasMaxLength(200);
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<Worker>(e =>
        {
            e.Property(x => x.EmployeeNumber).HasMaxLength(30);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.FullNameAr).HasMaxLength(200);
            e.Property(x => x.Nationality).HasMaxLength(60);
            e.Property(x => x.NationalId).HasMaxLength(30);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Category).HasMaxLength(30);
            e.Property(x => x.Shift).HasMaxLength(30);
            e.HasIndex(x => x.EmployeeNumber).IsUnique();
            e.HasIndex(x => x.NationalId);
            e.HasIndex(x => x.FullName);   // the paged worker list sorts by name; without this every page sorted the whole table
            e.HasOne(x => x.Employer).WithMany(x => x.Workers).HasForeignKey(x => x.EmployerId);
        });

        b.Entity<MaintenanceRequest>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.ReportedByName).HasMaxLength(200);
            e.Property(x => x.Category).HasMaxLength(30);
            e.Property(x => x.Priority).HasMaxLength(30);
            e.Property(x => x.Status).HasMaxLength(30);
            e.Property(x => x.Cost).HasPrecision(18, 2);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.Status, x.DueAt });
            e.HasOne(x => x.Building).WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Bed).WithMany().HasForeignKey(x => x.BedId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Technician).WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(x => x.IsOpen);
        });

        b.Entity<MaintenanceEvent>(e =>
        {
            e.Property(x => x.ByName).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.Status).HasMaxLength(30);
            e.Property(x => x.Code).HasMaxLength(60);
            e.Property(x => x.Args).HasMaxLength(2000);
            e.HasOne(x => x.Request).WithMany(x => x.Events).HasForeignKey(x => x.RequestId);
        });

        b.Entity<Attachment>(e =>
        {
            e.Property(x => x.EntityType).HasMaxLength(50);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.RelativePath).HasMaxLength(400);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
        });

        b.Entity<InventoryReport>(e =>
        {
            e.Property(x => x.CountedByName).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(2000);
            e.Property(x => x.ResolutionNote).HasMaxLength(2000);
            e.Property(x => x.ResolvedByName).HasMaxLength(200);
            e.HasIndex(x => new { x.BuildingId, x.CountedAt });
            e.HasOne(x => x.Building).WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<InventoryReportLine>(e =>
        {
            e.Property(x => x.ExpectedStatus).HasMaxLength(30);
            e.Property(x => x.ObservedStatus).HasMaxLength(30);
            e.Property(x => x.Discrepancy).HasMaxLength(40);
            e.Property(x => x.ObservedWorkerEmployeeNumber).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.ResolutionAction).HasMaxLength(30);
            e.Property(x => x.ResolutionNote).HasMaxLength(1000);
            e.Property(x => x.ResolvedByName).HasMaxLength(200);
            e.HasOne(x => x.Report).WithMany(x => x.Lines).HasForeignKey(x => x.ReportId);
            e.HasOne(x => x.MaintenanceRequest).WithMany().HasForeignKey(x => x.MaintenanceRequestId).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(x => x.IsDiscrepancy);
        });

        b.Entity<AppUser>(e =>
        {
            e.Property(x => x.EmployeeNumber).HasMaxLength(30);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.FullNameAr).HasMaxLength(200);
            e.Property(x => x.PreferredLanguage).HasMaxLength(5);
            e.Property(x => x.PasswordHash).HasMaxLength(500);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.MfaCodeHash).HasMaxLength(64);
            e.Property(x => x.PasswordResetTokenHash).HasMaxLength(64);
            e.HasIndex(x => x.EmployeeNumber).IsUnique();
            e.HasIndex(x => x.Email).IsUnique();
        });

        b.Entity<Role>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.NameAr).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(500);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Permission>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Feature).HasMaxLength(50);
            e.Property(x => x.Action).HasMaxLength(30);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<RolePermission>(e =>
        {
            e.HasKey(x => new { x.RoleId, x.PermissionId });
            e.HasOne(x => x.Role).WithMany(x => x.Permissions).HasForeignKey(x => x.RoleId);
            e.HasOne(x => x.Permission).WithMany(x => x.Roles).HasForeignKey(x => x.PermissionId);
        });

        b.Entity<UserRole>(e =>
        {
            e.HasKey(x => new { x.UserId, x.RoleId });
            e.HasOne(x => x.User).WithMany(x => x.Roles).HasForeignKey(x => x.UserId);
            e.HasOne(x => x.Role).WithMany(x => x.Users).HasForeignKey(x => x.RoleId);
        });

        b.Entity<UserBuilding>(e =>
        {
            e.HasKey(x => new { x.UserId, x.BuildingId });
            e.HasOne(x => x.User).WithMany(x => x.Buildings).HasForeignKey(x => x.UserId);
            e.HasOne(x => x.Building).WithMany().HasForeignKey(x => x.BuildingId);
        });

        b.Entity<RefreshToken>(e =>
        {
            e.Property(x => x.TokenHash).HasMaxLength(100);
            e.Property(x => x.ReplacedByTokenHash).HasMaxLength(100);
            e.Property(x => x.Device).HasMaxLength(200);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany(x => x.RefreshTokens).HasForeignKey(x => x.UserId);
            e.Ignore(x => x.IsActive);
        });

        b.Entity<ProcessedIdempotencyKey>(e =>
        {
            e.HasKey(x => new { x.Key, x.UserId });
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Route).HasMaxLength(200);
        });

        b.Entity<NumberSequence>(e =>
        {
            e.HasKey(x => x.Prefix);
            e.Property(x => x.Prefix).HasMaxLength(32);
        });

        b.ConfigurePreventiveMaintenance();
        b.ConfigureAudit();
        b.ConfigureMovementsAndContracts();
        b.ConfigureAssets();
        b.ConfigureNotifications();
        b.ConfigureAccessControl();
        b.ConfigureClientLogs();
        b.ConfigureSetup();
        b.ConfigureAddressesAndContacts();
        b.ConfigureEmailAndNotificationSetup();
    }
}
