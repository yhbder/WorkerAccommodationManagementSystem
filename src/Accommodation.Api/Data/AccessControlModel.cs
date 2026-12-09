using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for access-control groups and commands (kept out of AppDbContext).</summary>
public static class AccessControlModel
{
    public static void ConfigureAccessControl(this ModelBuilder b)
    {
        b.Entity<AccessGroup>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(50);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.NameAr).HasMaxLength(200);
            e.Property(x => x.ExternalId).HasMaxLength(100);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.BuildingId);
            e.HasOne(x => x.Building).WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AccessCommand>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(30);
            e.Property(x => x.Trigger).HasMaxLength(30);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.Property(x => x.ExternalReference).HasMaxLength(200);
            e.Property(x => x.CompletedByName).HasMaxLength(200);
            e.Property(x => x.CompletionNote).HasMaxLength(2000);
            e.Property(x => x.DedupeKey).HasMaxLength(120);
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => new { x.WorkerId, x.CreatedAt });
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.DedupeKey).IsUnique().HasFilter("[DedupeKey] IS NOT NULL");
            e.HasOne(x => x.Worker).WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.AccessGroup).WithMany().HasForeignKey(x => x.AccessGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Movement).WithMany().HasForeignKey(x => x.MovementId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.IsOpen);
        });

        b.Entity<SystemSettings>(e =>
        {
            e.Property(x => x.AccessControlMode).HasMaxLength(20);
            e.Property(x => x.AccessControlBaseUrl).HasMaxLength(300);
            e.Property(x => x.GoogleMapsApiKey).HasMaxLength(200);
        });
    }
}
