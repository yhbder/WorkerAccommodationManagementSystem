using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208210102_AddAddressesAndEmployerContacts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AddressLine",
            table: "Employers",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "Latitude",
            table: "Employers",
            type: "float",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "Longitude",
            table: "Employers",
            type: "float",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PlaceId",
            table: "Employers",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ShortAddress",
            table: "Employers",
            type: "nvarchar(8)",
            maxLength: 8,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AddressLine",
            table: "Buildings",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "Latitude",
            table: "Buildings",
            type: "float",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "Longitude",
            table: "Buildings",
            type: "float",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PlaceId",
            table: "Buildings",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ShortAddress",
            table: "Buildings",
            type: "nvarchar(8)",
            maxLength: 8,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "EmployerContacts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FullName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                JobTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Mobile = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                Email = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                AddressLine = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                ShortAddress = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: true),
                Latitude = table.Column<double>(type: "float", nullable: true),
                Longitude = table.Column<double>(type: "float", nullable: true),
                PlaceId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                IsPrimary = table.Column<bool>(type: "bit", nullable: false),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmployerContacts", x => x.Id);
                table.ForeignKey(
                    name: "FK_EmployerContacts_Employers_EmployerId",
                    column: x => x.EmployerId,
                    principalTable: "Employers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EmployerContacts_EmployerId_Primary",
            table: "EmployerContacts",
            column: "EmployerId",
            unique: true,
            filter: "[IsPrimary] = 1");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EmployerContacts");

        migrationBuilder.DropColumn(
            name: "AddressLine",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "Latitude",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "Longitude",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "PlaceId",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "ShortAddress",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "AddressLine",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "Latitude",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "Longitude",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "PlaceId",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "ShortAddress",
            table: "Buildings");
    }
}
