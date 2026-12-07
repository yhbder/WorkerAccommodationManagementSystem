using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261207073659_AddAuditTrail : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Workers",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Workers",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Workers",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Workers",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Users",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Users",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Users",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Users",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "UserRoles",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "UserRoles",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "UserRoles",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "UserRoles",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "UserBuildings",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "UserBuildings",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "UserBuildings",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "UserBuildings",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Sites",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Sites",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Sites",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Sites",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Rooms",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Rooms",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Rooms",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Rooms",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Roles",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Roles",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Roles",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Roles",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "RolePermissions",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "RolePermissions",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "RolePermissions",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "RolePermissions",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "PreventivePlans",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "PreventivePlans",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "PreventivePlans",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "PreventiveOccurrences",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "PreventiveOccurrences",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "PreventiveOccurrences",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "PreventiveOccurrences",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Permissions",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Permissions",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Permissions",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Permissions",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "MaintenanceRequests",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "MaintenanceRequests",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "MaintenanceRequests",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "MaintenanceRequests",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "MaintenanceEvents",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "MaintenanceEvents",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "MaintenanceEvents",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "MaintenanceEvents",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "InventoryReports",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "InventoryReports",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "InventoryReports",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "InventoryReports",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "InventoryReportLines",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "InventoryReportLines",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "InventoryReportLines",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "InventoryReportLines",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Floors",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Floors",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Floors",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Floors",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Employers",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Employers",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Employers",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Employers",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Buildings",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Buildings",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Buildings",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Buildings",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Beds",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Beds",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Beds",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Beds",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CreatedByUserId",
            table: "Attachments",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedOnUtc",
            table: "Attachments",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "SYSUTCDATETIME()");

        migrationBuilder.AddColumn<Guid>(
            name: "ModifiedByUserId",
            table: "Attachments",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ModifiedOnUtc",
            table: "Attachments",
            type: "datetime2",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AuditEntries",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                OccurredOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ActorName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Action = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                EntityType = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                EntityId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                TargetUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Changes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                IpAddress = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                RequestPath = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditEntries", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AuditEntries_ActorUserId_OccurredOnUtc",
            table: "AuditEntries",
            columns: new[] { "ActorUserId", "OccurredOnUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_AuditEntries_EntityType_EntityId",
            table: "AuditEntries",
            columns: new[] { "EntityType", "EntityId" });

        migrationBuilder.CreateIndex(
            name: "IX_AuditEntries_TargetUserId_OccurredOnUtc",
            table: "AuditEntries",
            columns: new[] { "TargetUserId", "OccurredOnUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AuditEntries");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Workers");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "UserRoles");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "UserRoles");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "UserRoles");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "UserRoles");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "UserBuildings");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "UserBuildings");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "UserBuildings");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "UserBuildings");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Sites");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Sites");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Sites");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Sites");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Roles");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Roles");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Roles");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Roles");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "RolePermissions");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "RolePermissions");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "RolePermissions");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "RolePermissions");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "PreventivePlans");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "PreventivePlans");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "PreventivePlans");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "PreventiveOccurrences");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "PreventiveOccurrences");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "PreventiveOccurrences");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "PreventiveOccurrences");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Permissions");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Permissions");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Permissions");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Permissions");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "MaintenanceRequests");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "MaintenanceRequests");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "MaintenanceRequests");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "MaintenanceRequests");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "MaintenanceEvents");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "MaintenanceEvents");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "MaintenanceEvents");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "MaintenanceEvents");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "InventoryReports");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "InventoryReports");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "InventoryReports");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "InventoryReports");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "InventoryReportLines");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Floors");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Floors");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Floors");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Floors");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Employers");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Buildings");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Beds");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Beds");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Beds");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Beds");

        migrationBuilder.DropColumn(
            name: "CreatedByUserId",
            table: "Attachments");

        migrationBuilder.DropColumn(
            name: "CreatedOnUtc",
            table: "Attachments");

        migrationBuilder.DropColumn(
            name: "ModifiedByUserId",
            table: "Attachments");

        migrationBuilder.DropColumn(
            name: "ModifiedOnUtc",
            table: "Attachments");
    }
}
