using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208081057_AddNumberSequences : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NumberSequences",
            columns: table => new
            {
                Prefix = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Next = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NumberSequences", x => x.Prefix);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "NumberSequences");
    }
}
