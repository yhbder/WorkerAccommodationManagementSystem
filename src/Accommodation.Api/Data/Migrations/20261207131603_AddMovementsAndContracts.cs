using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261207131603_AddMovementsAndContracts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ReservedForWorkerId",
            table: "Beds",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReservedUntil",
            table: "Beds",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "EmployerContracts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Number = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                ContractedBeds = table.Column<int>(type: "int", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmployerContracts", x => x.Id);
                table.ForeignKey(
                    name: "FK_EmployerContracts_Employers_EmployerId",
                    column: x => x.EmployerId,
                    principalTable: "Employers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Movements",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Number = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                WorkerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FromBedId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                FromLocation = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                ToBedId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ToLocation = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Reason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                OverContract = table.Column<bool>(type: "bit", nullable: false),
                ExceptionReason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                RequiresApproval = table.Column<bool>(type: "bit", nullable: false),
                RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RequestedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                DecidedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                DecidedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                DecisionNote = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                ExecutedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ExecutedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ExecutedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ReservedUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                KeyHandedOver = table.Column<bool>(type: "bit", nullable: false),
                CardHandedOver = table.Column<bool>(type: "bit", nullable: false),
                InspectionPassed = table.Column<bool>(type: "bit", nullable: true),
                InspectionNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Movements", x => x.Id);
                table.ForeignKey(
                    name: "FK_Movements_Beds_FromBedId",
                    column: x => x.FromBedId,
                    principalTable: "Beds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Movements_Beds_ToBedId",
                    column: x => x.ToBedId,
                    principalTable: "Beds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Movements_Workers_WorkerId",
                    column: x => x.WorkerId,
                    principalTable: "Workers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SystemSettings",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                ApproveReservations = table.Column<bool>(type: "bit", nullable: false),
                ApproveCheckIns = table.Column<bool>(type: "bit", nullable: false),
                ApproveTransfers = table.Column<bool>(type: "bit", nullable: false),
                ApproveCheckOuts = table.Column<bool>(type: "bit", nullable: false),
                ApproveMoveOuts = table.Column<bool>(type: "bit", nullable: false),
                ReservationExpiryHours = table.Column<int>(type: "int", nullable: false),
                OverContractPolicy = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                ContractExpiryWarningDays = table.Column<int>(type: "int", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SystemSettings", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ContractBuilding",
            columns: table => new
            {
                ContractId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BuildingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ContractBuilding", x => new { x.ContractId, x.BuildingId });
                table.ForeignKey(
                    name: "FK_ContractBuilding_Buildings_BuildingId",
                    column: x => x.BuildingId,
                    principalTable: "Buildings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ContractBuilding_EmployerContracts_ContractId",
                    column: x => x.ContractId,
                    principalTable: "EmployerContracts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Beds_ReservedForWorkerId",
            table: "Beds",
            column: "ReservedForWorkerId");

        migrationBuilder.CreateIndex(
            name: "IX_Beds_ReservedUntil",
            table: "Beds",
            column: "ReservedUntil",
            filter: "[ReservedUntil] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ContractBuilding_BuildingId",
            table: "ContractBuilding",
            column: "BuildingId");

        migrationBuilder.CreateIndex(
            name: "IX_EmployerContracts_EmployerId_EndDate",
            table: "EmployerContracts",
            columns: new[] { "EmployerId", "EndDate" });

        migrationBuilder.CreateIndex(
            name: "IX_EmployerContracts_Number",
            table: "EmployerContracts",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Movements_BatchId",
            table: "Movements",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_Movements_FromBedId",
            table: "Movements",
            column: "FromBedId");

        migrationBuilder.CreateIndex(
            name: "IX_Movements_Number",
            table: "Movements",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Movements_Status_RequestedAt",
            table: "Movements",
            columns: new[] { "Status", "RequestedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Movements_ToBedId",
            table: "Movements",
            column: "ToBedId");

        migrationBuilder.CreateIndex(
            name: "IX_Movements_WorkerId_RequestedAt",
            table: "Movements",
            columns: new[] { "WorkerId", "RequestedAt" });

        migrationBuilder.AddForeignKey(
            name: "FK_Beds_Workers_ReservedForWorkerId",
            table: "Beds",
            column: "ReservedForWorkerId",
            principalTable: "Workers",
            principalColumn: "Id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Beds_Workers_ReservedForWorkerId",
            table: "Beds");

        migrationBuilder.DropTable(
            name: "ContractBuilding");

        migrationBuilder.DropTable(
            name: "Movements");

        migrationBuilder.DropTable(
            name: "SystemSettings");

        migrationBuilder.DropTable(
            name: "EmployerContracts");

        migrationBuilder.DropIndex(
            name: "IX_Beds_ReservedForWorkerId",
            table: "Beds");

        migrationBuilder.DropIndex(
            name: "IX_Beds_ReservedUntil",
            table: "Beds");

        migrationBuilder.DropColumn(
            name: "ReservedForWorkerId",
            table: "Beds");

        migrationBuilder.DropColumn(
            name: "ReservedUntil",
            table: "Beds");
    }
}
