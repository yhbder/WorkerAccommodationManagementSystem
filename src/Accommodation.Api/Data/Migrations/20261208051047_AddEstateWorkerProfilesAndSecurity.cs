using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208051047_AddEstateWorkerProfilesAndSecurity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Category",
            table: "Workers",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "NationalIdExpiry",
            table: "Workers",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Shift",
            table: "Workers",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MfaAttempts",
            table: "Users",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "MfaCodeExpiresAt",
            table: "Users",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MfaCodeHash",
            table: "Users",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "PasswordResetExpiresAt",
            table: "Users",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PasswordResetTokenHash",
            table: "Users",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "NationalIdExpiryWarningDays",
            table: "SystemSettings",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "ContactEmail",
            table: "Employers",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ContactName",
            table: "Employers",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ContactPhone",
            table: "Employers",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Workers_NationalId",
            table: "Workers",
            column: "NationalId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Workers_NationalId",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "Category",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "NationalIdExpiry",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "Shift",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "MfaAttempts",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "MfaCodeExpiresAt",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "MfaCodeHash",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "PasswordResetExpiresAt",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "PasswordResetTokenHash",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "NationalIdExpiryWarningDays",
            table: "SystemSettings");

        migrationBuilder.DropColumn(
            name: "ContactEmail",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "ContactName",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "ContactPhone",
            table: "Employers");
    }
}
