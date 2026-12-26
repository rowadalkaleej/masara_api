using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226193729_ConsentHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_consents_on_file",
            schema: "diagnosis",
            table: "consents_on_file");

        // Each consent that is there gets an id of its own. The application gives the later ones theirs.
        migrationBuilder.AddColumn<Guid>(
            name: "Id",
            schema: "diagnosis",
            table: "consents_on_file",
            type: "uuid",
            nullable: false,
            defaultValueSql: "gen_random_uuid()");

        migrationBuilder.Sql("""alter table diagnosis.consents_on_file alter column "Id" drop default""");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReplacedAt",
            schema: "diagnosis",
            table: "consents_on_file",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddPrimaryKey(
            name: "PK_consents_on_file",
            schema: "diagnosis",
            table: "consents_on_file",
            column: "Id");

        migrationBuilder.CreateTable(
            name: "consent_openings",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConsentId = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_consent_openings", x => x.Id);
                table.ForeignKey(
                    name: "FK_consent_openings_consents_on_file_ConsentId",
                    column: x => x.ConsentId,
                    principalSchema: "diagnosis",
                    principalTable: "consents_on_file",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_consents_on_file_one_current",
            schema: "diagnosis",
            table: "consents_on_file",
            column: "EducationalDiagnosisId",
            unique: true,
            filter: "\"ReplacedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_consent_openings_ConsentId",
            schema: "diagnosis",
            table: "consent_openings",
            column: "ConsentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "consent_openings",
            schema: "diagnosis");

        // Before the history a diagnosis had one row. The files of the others stay in the storage.
        migrationBuilder.Sql("""delete from diagnosis.consents_on_file where "ReplacedAt" is not null""");

        migrationBuilder.DropPrimaryKey(
            name: "PK_consents_on_file",
            schema: "diagnosis",
            table: "consents_on_file");

        migrationBuilder.DropIndex(
            name: "IX_consents_on_file_one_current",
            schema: "diagnosis",
            table: "consents_on_file");

        migrationBuilder.DropColumn(
            name: "Id",
            schema: "diagnosis",
            table: "consents_on_file");

        migrationBuilder.DropColumn(
            name: "ReplacedAt",
            schema: "diagnosis",
            table: "consents_on_file");

        migrationBuilder.AddPrimaryKey(
            name: "PK_consents_on_file",
            schema: "diagnosis",
            table: "consents_on_file",
            column: "EducationalDiagnosisId");
    }
}
