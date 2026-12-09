using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accommodation.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261209124019_AddEmailAndNotificationSetup : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PreferredLanguage",
            table: "Users",
            type: "nvarchar(5)",
            maxLength: 5,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "EmailAccountSettings",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Enabled = table.Column<bool>(type: "bit", nullable: false),
                Host = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Port = table.Column<int>(type: "int", nullable: false),
                Security = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Username = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PasswordProtected = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                FromAddress = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                FromName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ReplyTo = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailAccountSettings", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "EmailMessages",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                To = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Subject = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ReplyTo = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Attempts = table.Column<int>(type: "int", nullable: false),
                LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                SentVia = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                NotificationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                DedupeKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                AttachmentName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                AttachmentContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                AttachmentContent = table.Column<byte[]>(type: "varbinary(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailMessages", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "NotificationEventSettings",
            columns: table => new
            {
                EventKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                Enabled = table.Column<bool>(type: "bit", nullable: false),
                InApp = table.Column<bool>(type: "bit", nullable: false),
                Email = table.Column<bool>(type: "bit", nullable: false),
                RolesJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                UserIdsJson = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                ToBuildingManagers = table.Column<bool>(type: "bit", nullable: false),
                ToAssignedTechnician = table.Column<bool>(type: "bit", nullable: false),
                ToRequester = table.Column<bool>(type: "bit", nullable: false),
                LeadDays = table.Column<int>(type: "int", nullable: true),
                Optional = table.Column<bool>(type: "bit", nullable: false),
                SubjectEn = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                SubjectAr = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                BodyEn = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                BodyAr = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationEventSettings", x => x.EventKey);
            });

        migrationBuilder.CreateTable(
            name: "UserNotificationPreferences",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EventKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                InApp = table.Column<bool>(type: "bit", nullable: false),
                Email = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserNotificationPreferences", x => new { x.UserId, x.EventKey });
                table.ForeignKey(
                    name: "FK_UserNotificationPreferences_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EmailMessages_CreatedAt",
            table: "EmailMessages",
            column: "CreatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_EmailMessages_NotificationId",
            table: "EmailMessages",
            column: "NotificationId");

        migrationBuilder.CreateIndex(
            name: "IX_EmailMessages_Status_NextAttemptAt",
            table: "EmailMessages",
            columns: new[] { "Status", "NextAttemptAt" });

        migrationBuilder.CreateIndex(
            name: "IX_EmailMessages_UserId_DedupeKey",
            table: "EmailMessages",
            columns: new[] { "UserId", "DedupeKey" },
            filter: "[DedupeKey] IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EmailAccountSettings");

        migrationBuilder.DropTable(
            name: "EmailMessages");

        migrationBuilder.DropTable(
            name: "NotificationEventSettings");

        migrationBuilder.DropTable(
            name: "UserNotificationPreferences");

        migrationBuilder.DropColumn(
            name: "PreferredLanguage",
            table: "Users");
    }
}
