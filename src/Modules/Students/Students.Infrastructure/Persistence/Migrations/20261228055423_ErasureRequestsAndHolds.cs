using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228055423_ErasureRequestsAndHolds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "FileChangedAt",
            schema: "students",
            table: "students",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "erasure_holds",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Reason = table.Column<short>(type: "smallint", nullable: false),
                Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                PlacedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PlacedBy = table.Column<Guid>(type: "uuid", nullable: true),
                LiftedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LiftedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_erasure_holds", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "erasure_requests",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                AskedBy = table.Column<short>(type: "smallint", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Relation = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Contact = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                GuardianshipProof = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RecordedOn = table.Column<DateOnly>(type: "date", nullable: false),
                RecordedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                ExtensionDays = table.Column<int>(type: "integer", nullable: true),
                ExtensionReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                ExtendedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ExtendedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ExtensionTelling = table.Column<short>(type: "smallint", nullable: true),
                Decision = table.Column<short>(type: "smallint", nullable: true),
                RefusalReason = table.Column<short>(type: "smallint", nullable: true),
                DecisionNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DecisionTelling = table.Column<short>(type: "smallint", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_erasure_requests", x => x.Id);
                table.CheckConstraint("ck_erasure_requests_contact", "\"Decision\" IS NULL OR \"Contact\" IS NULL");
                table.CheckConstraint("ck_erasure_requests_refusal", "(\"RefusalReason\" IS NOT NULL) = (\"Decision\" IS NOT DISTINCT FROM 2)");
            });

        migrationBuilder.CreateTable(
            name: "erasure_year_notices",
            schema: "students",
            columns: table => new
            {
                Year = table.Column<int>(type: "integer", nullable: false),
                LookedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_erasure_year_notices", x => x.Year);
            });

        migrationBuilder.CreateTable(
            name: "erasure_messages",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<short>(type: "smallint", nullable: false),
                Contact = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                RequestedOn = table.Column<DateOnly>(type: "date", nullable: false),
                DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                RefusalReason = table.Column<short>(type: "smallint", nullable: true),
                ExtensionReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                MedicalKept = table.Column<bool>(type: "boolean", nullable: false),
                MedicalKeptUntil = table.Column<DateOnly>(type: "date", nullable: true),
                BackupExpiresOn = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_erasure_messages", x => x.Id);
                table.ForeignKey(
                    name: "FK_erasure_messages_erasure_requests_RequestId",
                    column: x => x.RequestId,
                    principalSchema: "students",
                    principalTable: "erasure_requests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_erasure_holds_one_open",
            schema: "students",
            table: "erasure_holds",
            column: "StudentId",
            unique: true,
            filter: "\"LiftedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_erasure_holds_StudentId",
            schema: "students",
            table: "erasure_holds",
            column: "StudentId");

        migrationBuilder.CreateIndex(
            name: "IX_erasure_messages_RequestId",
            schema: "students",
            table: "erasure_messages",
            column: "RequestId");

        migrationBuilder.CreateIndex(
            name: "IX_erasure_requests_DueOn",
            schema: "students",
            table: "erasure_requests",
            column: "DueOn");

        migrationBuilder.CreateIndex(
            name: "ix_erasure_requests_one_open",
            schema: "students",
            table: "erasure_requests",
            column: "StudentId",
            unique: true,
            filter: "\"Decision\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_erasure_requests_StudentId",
            schema: "students",
            table: "erasure_requests",
            column: "StudentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "erasure_holds",
            schema: "students");

        migrationBuilder.DropTable(
            name: "erasure_messages",
            schema: "students");

        migrationBuilder.DropTable(
            name: "erasure_year_notices",
            schema: "students");

        migrationBuilder.DropTable(
            name: "erasure_requests",
            schema: "students");

        migrationBuilder.DropColumn(
            name: "FileChangedAt",
            schema: "students",
            table: "students");
    }
}
