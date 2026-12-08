using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208093801_AddClientLogs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ClientLogs",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UserName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                AppVersion = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                BuildNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Platform = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                DeviceModel = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                OsVersion = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                LastScreen = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Exception = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ClientLogs", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ClientLogs_ReceivedAt",
            table: "ClientLogs",
            column: "ReceivedAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ClientLogs");
    }
}
