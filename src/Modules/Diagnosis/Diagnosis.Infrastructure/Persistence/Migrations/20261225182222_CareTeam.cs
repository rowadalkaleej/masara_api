using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225182222_CareTeam : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "student_care_team_members",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RemovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_care_team_members", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_student_care_team_members_one_active",
            schema: "diagnosis",
            table: "student_care_team_members",
            columns: new[] { "StudentId", "UserId" },
            unique: true,
            filter: "\"RemovedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_student_care_team_members_UserId",
            schema: "diagnosis",
            table: "student_care_team_members",
            column: "UserId",
            filter: "\"RemovedAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "student_care_team_members",
            schema: "diagnosis");
    }
}
