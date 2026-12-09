using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208142826_AddServerTextCodes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Args",
            table: "Notifications",
            type: "nvarchar(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Code",
            table: "Notifications",
            type: "nvarchar(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Args",
            table: "MaintenanceEvents",
            type: "nvarchar(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Code",
            table: "MaintenanceEvents",
            type: "nvarchar(60)",
            maxLength: 60,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Args",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "Code",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "Args",
            table: "MaintenanceEvents");

        migrationBuilder.DropColumn(
            name: "Code",
            table: "MaintenanceEvents");
    }
}
