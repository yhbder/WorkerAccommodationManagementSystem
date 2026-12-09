using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for movements, employer contracts and the settings row (kept out of AppDbContext).</summary>
public static class MovementsModel
{
    public static void ConfigureMovementsAndContracts(this ModelBuilder b)
    {
        b.Entity<EmployerContract>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(50);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.EmployerId, x.EndDate });
            e.HasOne(x => x.Employer).WithMany().HasForeignKey(x => x.EmployerId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ContractBuilding>(e =>
        {
            e.HasKey(x => new { x.ContractId, x.BuildingId });
            e.HasOne(x => x.Contract).WithMany(x => x.Buildings).HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Building).WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ContractRoom>(e =>
        {
            e.HasKey(x => new { x.ContractId, x.RoomId });
            e.HasOne(x => x.Contract).WithMany(x => x.Rooms).HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Movement>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Type).HasMaxLength(30);
            e.Property(x => x.Status).HasMaxLength(30);
            e.Property(x => x.FromLocation).HasMaxLength(100);
            e.Property(x => x.ToLocation).HasMaxLength(100);
            e.Property(x => x.Reason).HasMaxLength(2000);
            e.Property(x => x.ExceptionReason).HasMaxLength(2000);
            e.Property(x => x.RequestedByName).HasMaxLength(200);
            e.Property(x => x.DecidedByName).HasMaxLength(200);
            e.Property(x => x.DecisionNote).HasMaxLength(2000);
            e.Property(x => x.ExecutedByName).HasMaxLength(200);
            e.Property(x => x.InspectionNotes).HasMaxLength(2000);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.WorkerId, x.RequestedAt });
            e.HasIndex(x => new { x.Status, x.RequestedAt });
            e.HasIndex(x => x.RequestedAt);   // the movements page lists newest first; a top-N sort of the table otherwise
            e.HasIndex(x => x.BatchId);
            e.HasOne(x => x.Worker).WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.FromBed).WithMany().HasForeignKey(x => x.FromBedId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ToBed).WithMany().HasForeignKey(x => x.ToBedId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.IsOpen);
        });

        b.Entity<SystemSettings>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.OverContractPolicy).HasMaxLength(30);
            e.Property(x => x.UpdatedByName).HasMaxLength(200);
        });
    }
}
