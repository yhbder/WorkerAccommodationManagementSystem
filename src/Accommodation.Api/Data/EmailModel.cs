using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for the e-mail account, the outbox and the notification setup (kept out of AppDbContext).</summary>
public static class EmailModel
{
    public static void ConfigureEmailAndNotificationSetup(this ModelBuilder b)
    {
        b.Entity<EmailAccountSettings>(e =>
        {
            e.ToTable("EmailAccountSettings");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Host).HasMaxLength(200);
            e.Property(x => x.Security).HasMaxLength(20);
            e.Property(x => x.Username).HasMaxLength(200);
            e.Property(x => x.PasswordProtected).HasMaxLength(2000);
            e.Property(x => x.FromAddress).HasMaxLength(200);
            e.Property(x => x.FromName).HasMaxLength(200);
            e.Property(x => x.ReplyTo).HasMaxLength(200);
            e.Property(x => x.UpdatedByName).HasMaxLength(200);
        });

        b.Entity<EmailOutboxMessage>(e =>
        {
            e.ToTable("EmailMessages");
            e.Property(x => x.To).HasMaxLength(2000);
            e.Property(x => x.Subject).HasMaxLength(500);
            e.Property(x => x.ReplyTo).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.Property(x => x.SentVia).HasMaxLength(20);
            e.Property(x => x.Kind).HasMaxLength(40);
            e.Property(x => x.DedupeKey).HasMaxLength(120);
            e.Property(x => x.AttachmentName).HasMaxLength(200);
            e.Property(x => x.AttachmentContentType).HasMaxLength(100);
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.NotificationId);
            e.HasIndex(x => new { x.UserId, x.DedupeKey }).HasFilter("[DedupeKey] IS NOT NULL");
        });

        b.Entity<NotificationEventSetting>(e =>
        {
            e.ToTable("NotificationEventSettings");
            e.HasKey(x => x.EventKey);
            e.Property(x => x.EventKey).HasMaxLength(60);
            e.Property(x => x.RolesJson).HasMaxLength(2000);
            e.Property(x => x.UserIdsJson).HasMaxLength(4000);
            e.Property(x => x.SubjectEn).HasMaxLength(300);
            e.Property(x => x.SubjectAr).HasMaxLength(300);
            e.Property(x => x.BodyEn).HasMaxLength(4000);
            e.Property(x => x.BodyAr).HasMaxLength(4000);
            e.Property(x => x.UpdatedByName).HasMaxLength(200);
        });

        b.Entity<UserNotificationPreference>(e =>
        {
            e.ToTable("UserNotificationPreferences");
            e.HasKey(x => new { x.UserId, x.EventKey });
            e.Property(x => x.EventKey).HasMaxLength(60);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
