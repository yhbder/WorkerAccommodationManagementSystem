using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

public static class AuditModel
{
    /// <summary>Audit trail table plus the creation stamp default on every <see cref="AuditableEntity"/>.</summary>
    public static void ConfigureAudit(this ModelBuilder b)
    {
        b.Entity<AuditEntry>(e =>
        {
            e.Property(x => x.ActorName).HasMaxLength(200);
            e.Property(x => x.Action).HasMaxLength(40);
            e.Property(x => x.EntityType).HasMaxLength(60);
            e.Property(x => x.EntityId).HasMaxLength(64);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.RequestPath).HasMaxLength(200);
            e.HasIndex(x => new { x.ActorUserId, x.OccurredOnUtc });
            e.HasIndex(x => new { x.TargetUserId, x.OccurredOnUtc });
            e.HasIndex(x => new { x.EntityType, x.EntityId });
        });

        // Rows that exist before the audit columns were added get the migration time as their creation stamp.
        foreach (var entity in b.Model.GetEntityTypes().Where(t => typeof(AuditableEntity).IsAssignableFrom(t.ClrType)))
            b.Entity(entity.ClrType).Property(nameof(AuditableEntity.CreatedOnUtc)).HasDefaultValueSql("SYSUTCDATETIME()");
    }
}
