using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20270101212109_DayOffNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(name: "Name", schema: "education", table: "days_off", newName: "NameAr");
        migrationBuilder.AddColumn<string>(
            name: "NameEn", schema: "education", table: "days_off", type: "character varying(200)", maxLength: 200, nullable: true);

        // A Day off that is there already has one name, which stands in both until a Supervisor removes it and adds it anew.
        migrationBuilder.Sql("""update education.days_off set "NameEn" = "NameAr";""");
        migrationBuilder.AlterColumn<string>(
            name: "NameEn", schema: "education", table: "days_off", type: "character varying(200)", maxLength: 200, nullable: false,
            oldClrType: typeof(string), oldType: "character varying(200)", oldMaxLength: 200, oldNullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "NameEn", schema: "education", table: "days_off");
        migrationBuilder.RenameColumn(name: "NameAr", schema: "education", table: "days_off", newName: "Name");
    }
}
