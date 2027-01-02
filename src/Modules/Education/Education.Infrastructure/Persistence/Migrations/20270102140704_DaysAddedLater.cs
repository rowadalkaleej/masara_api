using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20270102140704_DaysAddedLater : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        // A Day off that is there already had no change of its dates: all of its days are off since it was added. Its version, xmin, is in every table.
        migrationBuilder.AddColumn<string>(name: "AddedLater", schema: "education", table: "days_off", type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(name: "AddedLater", schema: "education", table: "days_off");
}
