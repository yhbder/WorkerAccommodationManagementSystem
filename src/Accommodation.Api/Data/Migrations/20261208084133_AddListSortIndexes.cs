using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208084133_AddListSortIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_Workers_FullName",
            table: "Workers",
            column: "FullName");

        migrationBuilder.CreateIndex(
            name: "IX_Movements_RequestedAt",
            table: "Movements",
            column: "RequestedAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Workers_FullName",
            table: "Workers");

        migrationBuilder.DropIndex(
            name: "IX_Movements_RequestedAt",
            table: "Movements");
    }
}
