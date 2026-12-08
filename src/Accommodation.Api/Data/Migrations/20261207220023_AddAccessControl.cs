using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261207220023_AddAccessControl : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AccessControlBaseUrl",
            table: "SystemSettings",
            type: "nvarchar(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AccessControlMode",
            table: "SystemSettings",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateTable(
            name: "AccessGroups",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                BuildingId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                IsRestricted = table.Column<bool>(type: "bit", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                ExternalId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccessGroups", x => x.Id);
                table.ForeignKey(
                    name: "FK_AccessGroups_Buildings_BuildingId",
                    column: x => x.BuildingId,
                    principalTable: "Buildings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AccessCommands",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Trigger = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                WorkerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AccessGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Attempts = table.Column<int>(type: "int", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                ExternalReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CompletedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CompletedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CompletionNote = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                DedupeKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccessCommands", x => x.Id);
                table.ForeignKey(
                    name: "FK_AccessCommands_AccessGroups_AccessGroupId",
                    column: x => x.AccessGroupId,
                    principalTable: "AccessGroups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccessCommands_Movements_MovementId",
                    column: x => x.MovementId,
                    principalTable: "Movements",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccessCommands_Workers_WorkerId",
                    column: x => x.WorkerId,
                    principalTable: "Workers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AccessCommands_AccessGroupId",
            table: "AccessCommands",
            column: "AccessGroupId");

        migrationBuilder.CreateIndex(
            name: "IX_AccessCommands_CreatedAt",
            table: "AccessCommands",
            column: "CreatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_AccessCommands_DedupeKey",
            table: "AccessCommands",
            column: "DedupeKey",
            unique: true,
            filter: "[DedupeKey] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_AccessCommands_MovementId",
            table: "AccessCommands",
            column: "MovementId");

        migrationBuilder.CreateIndex(
            name: "IX_AccessCommands_Status_NextAttemptAt",
            table: "AccessCommands",
            columns: new[] { "Status", "NextAttemptAt" });

        migrationBuilder.CreateIndex(
            name: "IX_AccessCommands_WorkerId_CreatedAt",
            table: "AccessCommands",
            columns: new[] { "WorkerId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_AccessGroups_BuildingId",
            table: "AccessGroups",
            column: "BuildingId");

        migrationBuilder.CreateIndex(
            name: "IX_AccessGroups_Code",
            table: "AccessGroups",
            column: "Code",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AccessCommands");

        migrationBuilder.DropTable(
            name: "AccessGroups");

        migrationBuilder.DropColumn(
            name: "AccessControlBaseUrl",
            table: "SystemSettings");

        migrationBuilder.DropColumn(
            name: "AccessControlMode",
            table: "SystemSettings");
    }
}
