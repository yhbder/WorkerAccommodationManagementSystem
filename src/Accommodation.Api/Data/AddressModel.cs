using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Common;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Data;

/// <summary>Model configuration for the owned <see cref="Address"/> value object and the employer contacts.</summary>
public static class AddressModel
{
    public static void ConfigureAddressesAndContacts(this ModelBuilder b)
    {
        b.Entity<Building>(e => e.OwnsAddress(x => x.Address));
        b.Entity<Employer>(e =>
        {
            e.OwnsAddress(x => x.Address);
            e.HasMany(x => x.Contacts).WithOne(x => x.Employer).HasForeignKey(x => x.EmployerId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EmployerContact>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.FullNameAr).HasMaxLength(200);
            e.Property(x => x.JobTitle).HasMaxLength(100);
            e.Property(x => x.JobTitleAr).HasMaxLength(100);
            e.Property(x => x.Phone).HasMaxLength(AddressRules.PhoneMaxLength);
            e.Property(x => x.Mobile).HasMaxLength(AddressRules.MobileMaxLength);
            e.Property(x => x.Email).HasMaxLength(200);
            e.OwnsAddress(x => x.Address);
            e.HasIndex(x => x.EmployerId);
            // The database guarantees one primary contact per employer as well as the API.
            e.HasIndex(x => x.EmployerId).IsUnique().HasFilter("[IsPrimary] = 1").HasDatabaseName("IX_EmployerContacts_EmployerId_Primary");
        });
    }

    /// <summary>
    /// The address shares the owner's table (AddressLine, ShortAddress, Latitude, Longitude, PlaceId and the National Address parts). It is required so
    /// EF always materialises it, even when every column is null; the fields themselves are optional.
    /// </summary>
    private static void OwnsAddress<T>(this Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, Address?>> navigation) where T : class
    {
        e.OwnsOne(navigation, a =>
        {
            a.Property(x => x.Line).HasColumnName("AddressLine").HasMaxLength(AddressRules.LineMaxLength);
            a.Property(x => x.ShortAddress).HasColumnName("ShortAddress").HasMaxLength(8);
            a.Property(x => x.Latitude).HasColumnName("Latitude");
            a.Property(x => x.Longitude).HasColumnName("Longitude");
            a.Property(x => x.PlaceId).HasColumnName("PlaceId").HasMaxLength(AddressRules.PlaceIdMaxLength);
            a.Property(x => x.BuildingNumber).HasColumnName("BuildingNumber").HasMaxLength(AddressRules.NumberMaxLength);
            a.Property(x => x.Street).HasColumnName("Street").HasMaxLength(AddressRules.StreetMaxLength);
            a.Property(x => x.District).HasColumnName("District").HasMaxLength(AddressRules.DistrictMaxLength);
            a.Property(x => x.City).HasColumnName("City").HasMaxLength(AddressRules.CityMaxLength);
            a.Property(x => x.Region).HasColumnName("Region").HasMaxLength(AddressRules.RegionMaxLength);
            a.Property(x => x.Country).HasColumnName("Country").HasMaxLength(AddressRules.CountryMaxLength);
            a.Property(x => x.PostalCode).HasColumnName("PostalCode").HasMaxLength(AddressRules.NumberMaxLength);
            a.Property(x => x.AdditionalNumber).HasColumnName("AdditionalNumber").HasMaxLength(AddressRules.NumberMaxLength);
            a.Ignore(x => x.IsEmpty);
        });
        e.Navigation(navigation).IsRequired();
    }
}
