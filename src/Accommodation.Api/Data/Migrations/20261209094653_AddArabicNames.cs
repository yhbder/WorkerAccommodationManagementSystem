using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddArabicNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "FullNameAr",
            table: "Workers",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FullNameAr",
            table: "Users",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            table: "Sites",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            table: "Roles",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            table: "Floors",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            table: "Employers",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            table: "Buildings",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            table: "Assets",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            table: "AccessGroups",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        // Existing rows keep their name as the English name; the Arabic name is filled only for the demo rows the seeder
        // created (matched by code and English name so a renamed row is left alone). Roles are backfilled by the seeder.
        migrationBuilder.Sql("UPDATE Sites SET NameAr = N'مجمع سكن العمال الرئيسي' WHERE NameAr IS NULL AND Code = 'MAIN' AND Name = 'CPC Main Workers'' Camp';");
        migrationBuilder.Sql("UPDATE Employers SET NameAr = N'الراجحي للمقاولات' WHERE NameAr IS NULL AND Code = 'ALR' AND Name = 'Al Rajhi Contracting';");
        migrationBuilder.Sql("UPDATE Employers SET NameAr = N'دلتا للمرافق' WHERE NameAr IS NULL AND Code = 'DLT' AND Name = 'Delta Facilities';");
        migrationBuilder.Sql("UPDATE Employers SET NameAr = N'خدمات البناء الخليجية' WHERE NameAr IS NULL AND Code = 'GLF' AND Name = 'Gulf Build Services';");
        migrationBuilder.Sql("UPDATE Buildings SET NameAr = N'مبنى النور' WHERE NameAr IS NULL AND Code = 'B1' AND Name = 'Al Noor Building';");
        migrationBuilder.Sql("UPDATE Buildings SET NameAr = N'مبنى السلام' WHERE NameAr IS NULL AND Code = 'B2' AND Name = 'Al Salam Building';");
        migrationBuilder.Sql("UPDATE Floors SET NameAr = N'الطابق الأرضي' WHERE NameAr IS NULL AND Name = 'Ground floor';");
        migrationBuilder.Sql("UPDATE Floors SET NameAr = N'الطابق ' + CAST(Number AS nvarchar(10)) WHERE NameAr IS NULL AND Name = 'Floor ' + CAST(Number AS nvarchar(10));");
        migrationBuilder.Sql("UPDATE g SET g.NameAr = N'أبواب ' + b.NameAr FROM AccessGroups g JOIN Buildings b ON b.Id = g.BuildingId WHERE g.NameAr IS NULL AND b.NameAr IS NOT NULL AND g.Name = b.Name + ' doors';");
        migrationBuilder.Sql("UPDATE AccessGroups SET NameAr = N'غرف المعدات والسطح (منطقة محظورة)' WHERE NameAr IS NULL AND Code = 'ACC-PLANT' AND Name = 'Plant rooms and roof (restricted)';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FullNameAr",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "FullNameAr",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "NameAr",
            table: "Sites");

        migrationBuilder.DropColumn(
            name: "NameAr",
            table: "Roles");

        migrationBuilder.DropColumn(
            name: "NameAr",
            table: "Floors");

        migrationBuilder.DropColumn(
            name: "NameAr",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "NameAr",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "NameAr",
            table: "Assets");

        migrationBuilder.DropColumn(
            name: "NameAr",
            table: "AccessGroups");
    }
}
