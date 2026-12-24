using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224061709_BranchCalendarSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "branch_calendar_settings",
            schema: "education",
            columns: table => new
            {
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                SchoolDays = table.Column<int[]>(type: "integer[]", nullable: false),
                SchoolDayMinutes = table.Column<int>(type: "integer", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_branch_calendar_settings", x => x.BranchId);
                table.CheckConstraint("ck_branch_calendar_settings_days", "cardinality(\"SchoolDays\") > 0");
                table.CheckConstraint("ck_branch_calendar_settings_minutes", "\"SchoolDayMinutes\" BETWEEN 1 AND 1440");
            });

        migrationBuilder.CreateTable(
            name: "days_off",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_days_off", x => x.Id);
                table.CheckConstraint("ck_days_off_dates", "\"EndDate\" >= \"StartDate\"");
            });

        migrationBuilder.CreateIndex(
            name: "IX_days_off_BranchId_StartDate",
            schema: "education",
            table: "days_off",
            columns: new[] { "BranchId", "StartDate" });

        // A date has one Day off in a branch.
        migrationBuilder.Sql(
            "ALTER TABLE education.days_off ADD CONSTRAINT ex_days_off_no_overlap EXCLUDE USING gist (" +
            "\"BranchId\" WITH =, daterange(\"StartDate\", \"EndDate\", '[]') WITH &&);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "branch_calendar_settings",
            schema: "education");

        migrationBuilder.DropTable(
            name: "days_off",
            schema: "education");
    }
}
