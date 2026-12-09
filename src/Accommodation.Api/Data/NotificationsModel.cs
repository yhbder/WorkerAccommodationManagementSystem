using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for notifications and report schedules (kept out of AppDbContext).</summary>
public static class NotificationsModel
{
    public static void ConfigureNotifications(this ModelBuilder b)
    {
        b.Entity<Notification>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(40);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(2000);
            e.Property(x => x.Link).HasMaxLength(300);
            e.Property(x => x.EmailStatus).HasMaxLength(20);
            e.Property(x => x.EmailError).HasMaxLength(1000);
            e.Property(x => x.DedupeKey).HasMaxLength(120);
            e.Property(x => x.Code).HasMaxLength(60);
            e.Property(x => x.Args).HasMaxLength(2000);
            e.HasIndex(x => new { x.UserId, x.ReadAt, x.CreatedAt });
            e.HasIndex(x => new { x.UserId, x.DedupeKey }).IsUnique().HasFilter("[DedupeKey] IS NOT NULL");
            e.HasIndex(x => new { x.EmailStatus, x.NextEmailAttemptAt });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ReportSchedule>(e =>
        {
            e.Property(x => x.ReportName).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.ParametersJson).HasMaxLength(4000);
            e.Property(x => x.Format).HasMaxLength(10);
            e.Property(x => x.Recipients).HasMaxLength(2000);
            e.Property(x => x.Frequency).HasMaxLength(20);
            e.Property(x => x.LastResult).HasMaxLength(1000);
            e.Property(x => x.CreatedByName).HasMaxLength(200);
            e.HasIndex(x => new { x.IsActive, x.NextRunAt });
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
