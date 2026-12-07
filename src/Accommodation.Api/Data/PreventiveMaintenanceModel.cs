using System.Text.Json;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Maintenance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for the preventive maintenance tables (kept out of AppDbContext to keep its edits small).</summary>
public static class PreventiveMaintenanceModel
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void ConfigurePreventiveMaintenance(this ModelBuilder b)
    {
        // The checklist DTO is a JSON value, never a table of its own.
        b.Ignore<PreventiveChecklistItemDto>();

        b.Entity<PreventivePlan>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.AssetTag).HasMaxLength(100);
            e.Property(x => x.Category).HasMaxLength(30);
            e.Property(x => x.Frequency).HasMaxLength(30);
            e.Property(x => x.Checklist).HasConversion(JsonConverter<List<string>>(), JsonComparer<List<string>, string>());
            e.HasIndex(x => new { x.BuildingId, x.IsActive });
            e.HasIndex(x => x.NextDueAt);
            e.HasOne(x => x.Building).WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Technician).WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<PreventiveOccurrence>(e =>
        {
            e.Property(x => x.Status).HasMaxLength(30);
            e.Property(x => x.CompletedByName).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.Checklist).HasConversion(JsonConverter<List<PreventiveChecklistItemDto>>(), JsonComparer<List<PreventiveChecklistItemDto>, PreventiveChecklistItemDto>());
            e.HasIndex(x => new { x.Status, x.DueAt });
            e.HasIndex(x => new { x.TechnicianId, x.Status });
            e.HasOne(x => x.Plan).WithMany(x => x.Occurrences).HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Technician).WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.MaintenanceRequest).WithMany().HasForeignKey(x => x.MaintenanceRequestId).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(x => x.IsOpen);
        });
    }

    private static Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<T, string> JsonConverter<T>() where T : class, new() =>
        new(v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<T>(v, Json) ?? new T());

    private static ValueComparer<TList> JsonComparer<TList, TItem>() where TList : List<TItem> =>
        new((a, b) => (a == null && b == null) || (a != null && b != null && a.SequenceEqual(b)),
            v => v.Aggregate(0, (h, i) => HashCode.Combine(h, i)),
            v => (TList)Activator.CreateInstance(typeof(TList), (IEnumerable<TItem>)v)!);
}
