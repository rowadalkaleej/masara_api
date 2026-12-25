using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225133237_RoomNamesAndAbsenceOverlap : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

        // A name is used once in a branch, whatever its case and whether the Room is active or not.
        migrationBuilder.Sql("DROP INDEX iep.ux_rooms_active_name;");
        migrationBuilder.Sql("CREATE UNIQUE INDEX ux_rooms_name ON iep.rooms (\"BranchId\", lower(\"Name\"));");

        // A person has one absence on a date in a branch.
        migrationBuilder.Sql(
            "ALTER TABLE iep.teacher_absences ADD CONSTRAINT ex_teacher_absences_no_overlap EXCLUDE USING gist (" +
            "\"BranchId\" WITH =, \"TeacherId\" WITH =, daterange(\"StartDate\", \"EndDate\", '[]') WITH &&);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE iep.teacher_absences DROP CONSTRAINT ex_teacher_absences_no_overlap;");
        migrationBuilder.Sql("DROP INDEX iep.ux_rooms_name;");
        migrationBuilder.Sql(
            "CREATE UNIQUE INDEX ux_rooms_active_name ON iep.rooms (\"BranchId\", lower(\"Name\")) WHERE \"IsActive\";");
        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,");
    }
}
