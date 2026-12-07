using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261207113803_AddInventoryResolution : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ResolvedAt",
            table: "InventoryReports",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ResolvedByName",
            table: "InventoryReports",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ResolvedByUserId",
            table: "InventoryReports",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "MaintenanceRequestId",
            table: "InventoryReportLines",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ResolutionAction",
            table: "InventoryReportLines",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ResolutionNote",
            table: "InventoryReportLines",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "Resolved",
            table: "InventoryReportLines",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ResolvedAt",
            table: "InventoryReportLines",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ResolvedByName",
            table: "InventoryReportLines",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ResolvedByUserId",
            table: "InventoryReportLines",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryReportLines_MaintenanceRequestId",
            table: "InventoryReportLines",
            column: "MaintenanceRequestId");

        migrationBuilder.AddForeignKey(
            name: "FK_InventoryReportLines_MaintenanceRequests_MaintenanceRequestId",
            table: "InventoryReportLines",
            column: "MaintenanceRequestId",
            principalTable: "MaintenanceRequests",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_InventoryReportLines_MaintenanceRequests_MaintenanceRequestId",
            table: "InventoryReportLines");

        migrationBuilder.DropIndex(
            name: "IX_InventoryReportLines_MaintenanceRequestId",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "ResolvedAt",
            table: "InventoryReports");

        migrationBuilder.DropColumn(
            name: "ResolvedByName",
            table: "InventoryReports");

        migrationBuilder.DropColumn(
            name: "ResolvedByUserId",
            table: "InventoryReports");

        migrationBuilder.DropColumn(
            name: "MaintenanceRequestId",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "ResolutionAction",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "ResolutionNote",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "Resolved",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "ResolvedAt",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "ResolvedByName",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "ResolvedByUserId",
            table: "InventoryReportLines");
    }
}
