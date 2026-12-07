using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261207211434_AddAssetRegister : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "AssetId",
            table: "MaintenanceRequests",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Assets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Tag = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Category = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                SerialNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Manufacturer = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Model = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                PurchaseDate = table.Column<DateOnly>(type: "date", nullable: true),
                PurchaseCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                WarrantyEnd = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                BuildingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                BedId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Assets", x => x.Id);
                table.ForeignKey(
                    name: "FK_Assets_Beds_BedId",
                    column: x => x.BedId,
                    principalTable: "Beds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Assets_Buildings_BuildingId",
                    column: x => x.BuildingId,
                    principalTable: "Buildings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Assets_Rooms_RoomId",
                    column: x => x.RoomId,
                    principalTable: "Rooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MaintenanceRequests_AssetId",
            table: "MaintenanceRequests",
            column: "AssetId");

        migrationBuilder.CreateIndex(
            name: "IX_Assets_BedId",
            table: "Assets",
            column: "BedId");

        migrationBuilder.CreateIndex(
            name: "IX_Assets_BuildingId_Status",
            table: "Assets",
            columns: new[] { "BuildingId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Assets_RoomId",
            table: "Assets",
            column: "RoomId");

        migrationBuilder.CreateIndex(
            name: "IX_Assets_Tag",
            table: "Assets",
            column: "Tag",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_MaintenanceRequests_Assets_AssetId",
            table: "MaintenanceRequests",
            column: "AssetId",
            principalTable: "Assets",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_MaintenanceRequests_Assets_AssetId",
            table: "MaintenanceRequests");

        migrationBuilder.DropTable(
            name: "Assets");

        migrationBuilder.DropIndex(
            name: "IX_MaintenanceRequests_AssetId",
            table: "MaintenanceRequests");

        migrationBuilder.DropColumn(
            name: "AssetId",
            table: "MaintenanceRequests");
    }
}
