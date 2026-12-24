using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224061712_InitialIep : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "iep");

        migrationBuilder.CreateTable(
            name: "rooms",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_rooms", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "teacher_absences",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_teacher_absences", x => x.Id);
                table.CheckConstraint("ck_teacher_absences_dates", "\"EndDate\" >= \"StartDate\"");
            });

        migrationBuilder.CreateIndex(
            name: "IX_rooms_BranchId",
            schema: "iep",
            table: "rooms",
            column: "BranchId");

        migrationBuilder.CreateIndex(
            name: "IX_teacher_absences_BranchId_TeacherId_StartDate",
            schema: "iep",
            table: "teacher_absences",
            columns: new[] { "BranchId", "TeacherId", "StartDate" });

        // Two active Rooms of a branch do not share a name, whatever its case.
        migrationBuilder.Sql(
            "CREATE UNIQUE INDEX ux_rooms_active_name ON iep.rooms (\"BranchId\", lower(\"Name\")) WHERE \"IsActive\";");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "rooms",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "teacher_absences",
            schema: "iep");
    }
}
