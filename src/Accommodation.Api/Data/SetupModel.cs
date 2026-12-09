using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for the Setup reference lists (kept out of AppDbContext).</summary>
public static class SetupModel
{
    public static void ConfigureSetup(this ModelBuilder b)
    {
        b.Entity<LookupItem>(e =>
        {
            e.ToTable("LookupItems");
            e.Property(x => x.Kind).HasMaxLength(30);
            e.Property(x => x.Code).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.NameAr).HasMaxLength(100);
            e.HasIndex(x => new { x.Kind, x.Code }).IsUnique();   // the database collation is case-insensitive, so "hvac" and "HVAC" clash
            e.HasIndex(x => x.ParentId);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<LocalizationResource>(e =>
        {
            e.ToTable("LocalizationResources");
            e.Property(x => x.Key).HasMaxLength(200);
            e.Property(x => x.English).HasMaxLength(4000);
            e.Property(x => x.Arabic).HasMaxLength(4000);
            e.Property(x => x.DefaultEnglish).HasMaxLength(4000);
            e.Property(x => x.DefaultArabic).HasMaxLength(4000);
            e.HasIndex(x => x.Key).IsUnique();
        });
    }
}
