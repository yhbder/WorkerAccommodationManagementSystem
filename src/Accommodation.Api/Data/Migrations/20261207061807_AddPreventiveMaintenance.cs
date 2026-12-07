using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261207061807_AddPreventiveMaintenance : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PreventivePlans",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Category = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                BuildingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                AssetTag = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Frequency = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Interval = table.Column<int>(type: "int", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                NextDueAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TechnicianId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Checklist = table.Column<string>(type: "nvarchar(max)", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PreventivePlans", x => x.Id);
                table.ForeignKey(
                    name: "FK_PreventivePlans_Buildings_BuildingId",
                    column: x => x.BuildingId,
                    principalTable: "Buildings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PreventivePlans_Rooms_RoomId",
                    column: x => x.RoomId,
                    principalTable: "Rooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PreventivePlans_Users_TechnicianId",
                    column: x => x.TechnicianId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "PreventiveOccurrences",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DueAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                TechnicianId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CompletedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CompletedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Checklist = table.Column<string>(type: "nvarchar(max)", nullable: false),
                MaintenanceRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PreventiveOccurrences", x => x.Id);
                table.ForeignKey(
                    name: "FK_PreventiveOccurrences_MaintenanceRequests_MaintenanceRequestId",
                    column: x => x.MaintenanceRequestId,
                    principalTable: "MaintenanceRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_PreventiveOccurrences_PreventivePlans_PlanId",
                    column: x => x.PlanId,
                    principalTable: "PreventivePlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_PreventiveOccurrences_Users_TechnicianId",
                    column: x => x.TechnicianId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PreventiveOccurrences_MaintenanceRequestId",
            table: "PreventiveOccurrences",
            column: "MaintenanceRequestId");

        migrationBuilder.CreateIndex(
            name: "IX_PreventiveOccurrences_PlanId",
            table: "PreventiveOccurrences",
            column: "PlanId");

        migrationBuilder.CreateIndex(
            name: "IX_PreventiveOccurrences_Status_DueAt",
            table: "PreventiveOccurrences",
            columns: new[] { "Status", "DueAt" });

        migrationBuilder.CreateIndex(
            name: "IX_PreventiveOccurrences_TechnicianId_Status",
            table: "PreventiveOccurrences",
            columns: new[] { "TechnicianId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_PreventivePlans_BuildingId_IsActive",
            table: "PreventivePlans",
            columns: new[] { "BuildingId", "IsActive" });

        migrationBuilder.CreateIndex(
            name: "IX_PreventivePlans_NextDueAt",
            table: "PreventivePlans",
            column: "NextDueAt");

        migrationBuilder.CreateIndex(
            name: "IX_PreventivePlans_RoomId",
            table: "PreventivePlans",
            column: "RoomId");

        migrationBuilder.CreateIndex(
            name: "IX_PreventivePlans_TechnicianId",
            table: "PreventivePlans",
            column: "TechnicianId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PreventiveOccurrences");

        migrationBuilder.DropTable(
            name: "PreventivePlans");
    }
}
