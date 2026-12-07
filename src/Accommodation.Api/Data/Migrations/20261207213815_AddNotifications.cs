using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261207213815_AddNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "EmailNotifications",
            table: "Users",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "Notifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Type = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Body = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Link = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ReadAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EmailStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                EmailAttempts = table.Column<int>(type: "int", nullable: false),
                NextEmailAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EmailSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EmailError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                DedupeKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Notifications", x => x.Id);
                table.ForeignKey(
                    name: "FK_Notifications_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ReportSchedules",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ReportName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ParametersJson = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                Format = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                Recipients = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Frequency = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                DayOfWeek = table.Column<string>(type: "nvarchar(max)", nullable: true),
                DayOfMonth = table.Column<int>(type: "int", nullable: true),
                TimeOfDay = table.Column<TimeOnly>(type: "time", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                NextRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastResult = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                LastRunSucceeded = table.Column<bool>(type: "bit", nullable: false),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CreatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReportSchedules", x => x.Id);
                table.ForeignKey(
                    name: "FK_ReportSchedules_Users_CreatedByUserId",
                    column: x => x.CreatedByUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_EmailStatus_NextEmailAttemptAt",
            table: "Notifications",
            columns: new[] { "EmailStatus", "NextEmailAttemptAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_UserId_DedupeKey",
            table: "Notifications",
            columns: new[] { "UserId", "DedupeKey" },
            unique: true,
            filter: "[DedupeKey] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_UserId_ReadAt_CreatedAt",
            table: "Notifications",
            columns: new[] { "UserId", "ReadAt", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_ReportSchedules_CreatedByUserId",
            table: "ReportSchedules",
            column: "CreatedByUserId");

        migrationBuilder.CreateIndex(
            name: "IX_ReportSchedules_IsActive_NextRunAt",
            table: "ReportSchedules",
            columns: new[] { "IsActive", "NextRunAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Notifications");

        migrationBuilder.DropTable(
            name: "ReportSchedules");

        migrationBuilder.DropColumn(
            name: "EmailNotifications",
            table: "Users");
    }
}
