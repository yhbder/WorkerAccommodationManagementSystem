using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for the field app's crash reports (kept out of AppDbContext).</summary>
public static class ClientLogsModel
{
    public static void ConfigureClientLogs(this ModelBuilder b)
    {
        b.Entity<ClientLog>(e =>
        {
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.AppVersion).HasMaxLength(40);
            e.Property(x => x.BuildNumber).HasMaxLength(40);
            e.Property(x => x.Platform).HasMaxLength(30);
            e.Property(x => x.DeviceModel).HasMaxLength(120);
            e.Property(x => x.OsVersion).HasMaxLength(60);
            e.Property(x => x.LastScreen).HasMaxLength(200);
            e.Property(x => x.Exception).HasMaxLength(ClientLogRequest.MaxExceptionLength);
            e.HasIndex(x => x.ReceivedAt);                 // the admin list reads newest first; the purge deletes oldest first
            // No foreign key: a deleted user must not take the crash history with it, and the report must never fail on it.
        });
    }
}
