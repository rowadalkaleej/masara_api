using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226223751_EditIepObjectives : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_iep_objectives_IepId_CatalogObjectiveId",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.AddColumn<bool>(
            name: "IsBaselineCorrected",
            schema: "iep",
            table: "iep_objectives",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "MinimumAttempts",
            schema: "iep",
            table: "iep_objectives",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Status",
            schema: "iep",
            table: "iep_objectives",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "NotStarted");

        // As a new objective gets it.
        migrationBuilder.Sql("update iep.iep_objectives set \"MinimumAttempts\" = 5 where \"MeasurementType\" = 'PercentCorrect'");

        migrationBuilder.AddColumn<string>(
            name: "StopReason",
            schema: "iep",
            table: "iep_objectives",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "StoppedAt",
            schema: "iep",
            table: "iep_objectives",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "StoppedBy",
            schema: "iep",
            table: "iep_objectives",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid[]>(
            name: "StoppedPoints",
            schema: "iep",
            table: "iep_objectives",
            type: "uuid[]",
            nullable: false,
            defaultValue: new Guid[0]);

        migrationBuilder.AddColumn<int>(
            name: "Trials",
            schema: "iep",
            table: "iep_objectives",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "iep_objective_sources",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                DiagnosisNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DiagnosisNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_objective_sources", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_objective_sources_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_iep_objective_sources_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_objectives_IepId_CatalogObjectiveId",
            schema: "iep",
            table: "iep_objectives",
            columns: new[] { "IepId", "CatalogObjectiveId" },
            unique: true,
            filter: "\"Status\" <> 'Stopped'");

        migrationBuilder.CreateIndex(
            name: "IX_iep_objective_sources_DiagnosisId",
            schema: "iep",
            table: "iep_objective_sources",
            column: "DiagnosisId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_objective_sources_IepId",
            schema: "iep",
            table: "iep_objective_sources",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_objective_sources_ObjectiveId_DiagnosisId",
            schema: "iep",
            table: "iep_objective_sources",
            columns: new[] { "ObjectiveId", "DiagnosisId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_objective_sources",
            schema: "iep");

        migrationBuilder.DropIndex(
            name: "IX_iep_objectives_IepId_CatalogObjectiveId",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "IsBaselineCorrected",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "MinimumAttempts",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "Status",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "StopReason",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "StoppedAt",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "StoppedBy",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "StoppedPoints",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "Trials",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.CreateIndex(
            name: "IX_iep_objectives_IepId_CatalogObjectiveId",
            schema: "iep",
            table: "iep_objectives",
            columns: new[] { "IepId", "CatalogObjectiveId" },
            unique: true);
    }
}
