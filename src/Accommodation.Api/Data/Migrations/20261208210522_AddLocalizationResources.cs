using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208210522_AddLocalizationResources : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LocalizationResources",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                English = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                Arabic = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                DefaultEnglish = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                DefaultArabic = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                IsCustomized = table.Column<bool>(type: "bit", nullable: false),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LocalizationResources", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LocalizationResources_Key",
            table: "LocalizationResources",
            column: "Key",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LocalizationResources");
    }
}
