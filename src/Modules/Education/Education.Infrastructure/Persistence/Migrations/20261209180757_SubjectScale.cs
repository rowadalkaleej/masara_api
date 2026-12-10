using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209180757_SubjectScale : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>(
            name: "ResultLayout",
            schema: "education",
            table: "programs",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "ResultLayout",
            schema: "education",
            table: "grades",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "CreditHours",
            schema: "education",
            table: "grade_subjects",
            type: "numeric(4,2)",
            precision: 4,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "MaxMark",
            schema: "education",
            table: "grade_subjects",
            type: "numeric(6,2)",
            precision: 6,
            scale: 2,
            nullable: false,
            defaultValue: 100m);

        migrationBuilder.AddColumn<decimal>(
            name: "PassMark",
            schema: "education",
            table: "grade_subjects",
            type: "numeric(6,2)",
            precision: 6,
            scale: 2,
            nullable: false,
            defaultValue: 60m);

        migrationBuilder.AddColumn<short>(
            name: "ResultLayout",
            schema: "education",
            table: "grade_subjects",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "Weight",
            schema: "education",
            table: "grade_subjects",
            type: "numeric(6,2)",
            precision: 6,
            scale: 2,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "grade_subject_components",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                GradeSubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                TermSequence = table.Column<int>(type: "integer", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                MaxMark = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_grade_subject_components", x => x.Id);
                table.ForeignKey(
                    name: "FK_grade_subject_components_grade_subjects_GradeSubjectId",
                    column: x => x.GradeSubjectId,
                    principalSchema: "education",
                    principalTable: "grade_subjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_grade_subject_components_GradeSubjectId_Sequence",
            schema: "education",
            table: "grade_subject_components",
            columns: new[] { "GradeSubjectId", "Sequence" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "grade_subject_components",
            schema: "education");

        migrationBuilder.DropColumn(
            name: "ResultLayout",
            schema: "education",
            table: "programs");

        migrationBuilder.DropColumn(
            name: "ResultLayout",
            schema: "education",
            table: "grades");

        migrationBuilder.DropColumn(
            name: "CreditHours",
            schema: "education",
            table: "grade_subjects");

        migrationBuilder.DropColumn(
            name: "MaxMark",
            schema: "education",
            table: "grade_subjects");

        migrationBuilder.DropColumn(
            name: "PassMark",
            schema: "education",
            table: "grade_subjects");

        migrationBuilder.DropColumn(
            name: "ResultLayout",
            schema: "education",
            table: "grade_subjects");

        migrationBuilder.DropColumn(
            name: "Weight",
            schema: "education",
            table: "grade_subjects");
    }
}
