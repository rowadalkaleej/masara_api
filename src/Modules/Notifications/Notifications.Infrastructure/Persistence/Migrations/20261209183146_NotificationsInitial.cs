using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209183146_NotificationsInitial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "notifications");

        migrationBuilder.CreateTable(
            name: "notifications",
            schema: "notifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                TemplateKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                TitleAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                TitleEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                BodyAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                BodyEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                Link = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                StudentId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_notifications", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "one_time_codes",
            schema: "notifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Purpose = table.Column<short>(type: "smallint", nullable: false),
                CodeHash = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_one_time_codes", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "templates",
            schema: "notifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Channel = table.Column<short>(type: "smallint", nullable: false),
                TitleAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                TitleEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                BodyAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                BodyEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_templates", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "deliveries",
            schema: "notifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NotificationId = table.Column<Guid>(type: "uuid", nullable: false),
                Channel = table.Column<short>(type: "smallint", nullable: false),
                Destination = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                ProviderMessageId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                LastError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_deliveries", x => x.Id);
                table.ForeignKey(
                    name: "FK_deliveries_notifications_NotificationId",
                    column: x => x.NotificationId,
                    principalSchema: "notifications",
                    principalTable: "notifications",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_deliveries_NotificationId",
            schema: "notifications",
            table: "deliveries",
            column: "NotificationId");

        migrationBuilder.CreateIndex(
            name: "IX_deliveries_Status_CreatedAt",
            schema: "notifications",
            table: "deliveries",
            columns: new[] { "Status", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "ix_notifications_unread",
            schema: "notifications",
            table: "notifications",
            column: "UserId",
            filter: "\"ReadAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_notifications_UserId_CreatedAt",
            schema: "notifications",
            table: "notifications",
            columns: new[] { "UserId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_one_time_codes_Phone_Purpose_CreatedAt",
            schema: "notifications",
            table: "one_time_codes",
            columns: new[] { "Phone", "Purpose", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_templates_Key_Channel",
            schema: "notifications",
            table: "templates",
            columns: new[] { "Key", "Channel" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "deliveries",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "one_time_codes",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "templates",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "notifications",
            schema: "notifications");
    }
}
