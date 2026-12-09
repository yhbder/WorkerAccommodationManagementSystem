using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for the asset register (kept out of AppDbContext).</summary>
public static class AssetsModel
{
    public static void ConfigureAssets(this ModelBuilder b)
    {
        b.Entity<Asset>(e =>
        {
            e.Property(x => x.Tag).HasMaxLength(50);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.NameAr).HasMaxLength(200);
            e.Property(x => x.Category).HasMaxLength(30);
            e.Property(x => x.Status).HasMaxLength(30);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
            e.Property(x => x.Manufacturer).HasMaxLength(100);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.PurchaseCost).HasPrecision(18, 2);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => x.Tag).IsUnique();
            e.HasIndex(x => new { x.BuildingId, x.Status });
            e.HasIndex(x => x.RoomId);
            // No cascades: a building, room or bed with equipment on it is not deleted by accident, and
            // SQL Server refuses a second cascade path through Building → Room anyway.
            e.HasOne(x => x.Building).WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Bed).WithMany().HasForeignKey(x => x.BedId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<MaintenanceRequest>(e =>
        {
            e.HasIndex(x => x.AssetId);
            e.HasOne(x => x.Asset).WithMany(a => a.MaintenanceRequests).HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
