using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261209071626_AddNationalAddressPartsAndContactPhones : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AdditionalNumber",
            table: "Employers",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BuildingNumber",
            table: "Employers",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "City",
            table: "Employers",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Country",
            table: "Employers",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "District",
            table: "Employers",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PostalCode",
            table: "Employers",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Region",
            table: "Employers",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Street",
            table: "Employers",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AdditionalNumber",
            table: "EmployerContacts",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BuildingNumber",
            table: "EmployerContacts",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "City",
            table: "EmployerContacts",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Country",
            table: "EmployerContacts",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "District",
            table: "EmployerContacts",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FullNameAr",
            table: "EmployerContacts",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "JobTitleAr",
            table: "EmployerContacts",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Phone",
            table: "EmployerContacts",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PostalCode",
            table: "EmployerContacts",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Region",
            table: "EmployerContacts",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Street",
            table: "EmployerContacts",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AdditionalNumber",
            table: "Buildings",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BuildingNumber",
            table: "Buildings",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "City",
            table: "Buildings",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Country",
            table: "Buildings",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "District",
            table: "Buildings",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PostalCode",
            table: "Buildings",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Region",
            table: "Buildings",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Street",
            table: "Buildings",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AdditionalNumber",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "BuildingNumber",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "City",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "Country",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "District",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "PostalCode",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "Region",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "Street",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "AdditionalNumber",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "BuildingNumber",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "City",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "Country",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "District",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "FullNameAr",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "JobTitleAr",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "Phone",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "PostalCode",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "Region",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "Street",
            table: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "AdditionalNumber",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "BuildingNumber",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "City",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "Country",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "District",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "PostalCode",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "Region",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "Street",
            table: "Buildings");
    }
}
