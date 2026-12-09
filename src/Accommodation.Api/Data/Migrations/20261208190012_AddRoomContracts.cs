using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208190012_AddRoomContracts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "BedsPerRoom",
            table: "EmployerContracts",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ContractedRooms",
            table: "EmployerContracts",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "Unit",
            table: "EmployerContracts",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: false,
            defaultValue: "Beds");   // every contract so far is by beds

        migrationBuilder.CreateTable(
            name: "ContractRooms",
            columns: table => new
            {
                ContractId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ContractRooms", x => new { x.ContractId, x.RoomId });
                table.ForeignKey(
                    name: "FK_ContractRooms_EmployerContracts_ContractId",
                    column: x => x.ContractId,
                    principalTable: "EmployerContracts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ContractRooms_Rooms_RoomId",
                    column: x => x.RoomId,
                    principalTable: "Rooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ContractRooms_RoomId",
            table: "ContractRooms",
            column: "RoomId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ContractRooms");

        migrationBuilder.DropColumn(
            name: "BedsPerRoom",
            table: "EmployerContracts");

        migrationBuilder.DropColumn(
            name: "ContractedRooms",
            table: "EmployerContracts");

        migrationBuilder.DropColumn(
            name: "Unit",
            table: "EmployerContracts");
    }
}
