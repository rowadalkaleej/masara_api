using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226212647_StudentIeps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ieps",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                EducationalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ActivateBy = table.Column<DateOnly>(type: "date", nullable: false),
                AgeInMonths = table.Column<int>(type: "integer", nullable: false),
                AgeRangeId = table.Column<Guid>(type: "uuid", nullable: true),
                AgeRangeCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                AgeRangeNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                AgeRangeNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                AgeRangeStartMonths = table.Column<int>(type: "integer", nullable: true),
                AgeRangeEndMonths = table.Column<int>(type: "integer", nullable: true),
                IsAgeRangeChosen = table.Column<bool>(type: "boolean", nullable: false),
                TemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                TemplateCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                TemplateNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                TemplateNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Length = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                LengthMonths = table.Column<int>(type: "integer", nullable: true),
                NoticeDays = table.Column<int>(type: "integer", nullable: false),
                GraceDays = table.Column<int>(type: "integer", nullable: false),
                BehaviourPlan = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                TransitionPlan = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                FamilyRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Consultation = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SessionsWithoutImprovement = table.Column<int>(type: "integer", nullable: true),
                DaysWithoutSession = table.Column<int>(type: "integer", nullable: true),
                FollowUpCheckDays = table.Column<int>(type: "integer", nullable: true),
                MasterySessions = table.Column<int>(type: "integer", nullable: false),
                MasteryConsecutive = table.Column<bool>(type: "boolean", nullable: false),
                GuardianSees = table.Column<string[]>(type: "text[]", nullable: false),
                SettingsChangedByHand = table.Column<string[]>(type: "text[]", nullable: false),
                FamilyPriorities = table.Column<string>(type: "text", nullable: true),
                StudentViews = table.Column<string>(type: "text", nullable: true),
                SetUpAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SetUpBy = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ieps", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "iep_goals",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                DomainId = table.Column<Guid>(type: "uuid", nullable: false),
                DomainCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                DomainNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DomainNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                SubjectCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                SubjectNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                SubjectNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_goals", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_goals_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_history",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                DoneBy = table.Column<Guid>(type: "uuid", nullable: false),
                DoneAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Changes = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_history", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_history_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_present_levels",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                DomainId = table.Column<Guid>(type: "uuid", nullable: false),
                DomainCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                DomainNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DomainNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                StrengthsAr = table.Column<string>(type: "text", nullable: true),
                StrengthsEn = table.Column<string>(type: "text", nullable: true),
                NeedsAr = table.Column<string>(type: "text", nullable: true),
                NeedsEn = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_present_levels", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_present_levels_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_objectives",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                GoalId = table.Column<Guid>(type: "uuid", nullable: false),
                CatalogObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                PerformanceAr = table.Column<string>(type: "text", nullable: true),
                PerformanceEn = table.Column<string>(type: "text", nullable: true),
                ConditionAr = table.Column<string>(type: "text", nullable: true),
                ConditionEn = table.Column<string>(type: "text", nullable: true),
                CriterionAr = table.Column<string>(type: "text", nullable: true),
                CriterionEn = table.Column<string>(type: "text", nullable: true),
                MeasurementType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                UnitAr = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                UnitEn = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Direction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Baseline = table.Column<decimal>(type: "numeric", nullable: true),
                BaselineOn = table.Column<DateOnly>(type: "date", nullable: true),
                Target = table.Column<decimal>(type: "numeric", nullable: true),
                MasterySessions = table.Column<int>(type: "integer", nullable: false),
                MasteryConsecutive = table.Column<bool>(type: "boolean", nullable: false),
                Priority = table.Column<int>(type: "integer", nullable: true),
                ResponsibleId = table.Column<Guid>(type: "uuid", nullable: true),
                StrategyId = table.Column<Guid>(type: "uuid", nullable: true),
                StrategyCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                StrategyNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                StrategyNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                FamilyActivityAr = table.Column<string>(type: "text", nullable: true),
                FamilyActivityEn = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_objectives", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_objectives_iep_goals_GoalId",
                    column: x => x.GoalId,
                    principalSchema: "iep",
                    principalTable: "iep_goals",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_iep_objectives_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_points",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                GoalId = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: true),
                SkillItemId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                UnitAr = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                UnitEn = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Target = table.Column<decimal>(type: "numeric", nullable: true),
                Direction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Rating = table.Column<int>(type: "integer", nullable: true),
                Value = table.Column<decimal>(type: "numeric", nullable: true),
                IsYes = table.Column<bool>(type: "boolean", nullable: true),
                ScoredOn = table.Column<DateOnly>(type: "date", nullable: true),
                IsStrength = table.Column<bool>(type: "boolean", nullable: false),
                Priority = table.Column<int>(type: "integer", nullable: true),
                AuthorId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_points", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_points_iep_goals_GoalId",
                    column: x => x.GoalId,
                    principalSchema: "iep",
                    principalTable: "iep_goals",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_iep_points_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_iep_points_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_goals_DomainId",
            schema: "iep",
            table: "iep_goals",
            column: "DomainId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_goals_IepId_DomainId_SubjectId",
            schema: "iep",
            table: "iep_goals",
            columns: new[] { "IepId", "DomainId", "SubjectId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_iep_goals_SubjectId",
            schema: "iep",
            table: "iep_goals",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_history_IepId_DoneAt",
            schema: "iep",
            table: "iep_history",
            columns: new[] { "IepId", "DoneAt" });

        migrationBuilder.CreateIndex(
            name: "IX_iep_objectives_CatalogObjectiveId",
            schema: "iep",
            table: "iep_objectives",
            column: "CatalogObjectiveId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_objectives_GoalId",
            schema: "iep",
            table: "iep_objectives",
            column: "GoalId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_objectives_IepId_CatalogObjectiveId",
            schema: "iep",
            table: "iep_objectives",
            columns: new[] { "IepId", "CatalogObjectiveId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_objectives_StrategyId",
            schema: "iep",
            table: "iep_objectives",
            column: "StrategyId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_points_GoalId",
            schema: "iep",
            table: "iep_points",
            column: "GoalId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_points_IepId_SkillItemId",
            schema: "iep",
            table: "iep_points",
            columns: new[] { "IepId", "SkillItemId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_points_ObjectiveId",
            schema: "iep",
            table: "iep_points",
            column: "ObjectiveId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_points_SkillItemId",
            schema: "iep",
            table: "iep_points",
            column: "SkillItemId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_present_levels_DomainId",
            schema: "iep",
            table: "iep_present_levels",
            column: "DomainId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_present_levels_IepId_DomainId",
            schema: "iep",
            table: "iep_present_levels",
            columns: new[] { "IepId", "DomainId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ieps_AgeRangeId",
            schema: "iep",
            table: "ieps",
            column: "AgeRangeId");

        migrationBuilder.CreateIndex(
            name: "IX_ieps_EducationalDiagnosisId",
            schema: "iep",
            table: "ieps",
            column: "EducationalDiagnosisId");

        migrationBuilder.CreateIndex(
            name: "IX_ieps_StudentId_CreatedAt",
            schema: "iep",
            table: "ieps",
            columns: new[] { "StudentId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_ieps_TemplateId",
            schema: "iep",
            table: "ieps",
            column: "TemplateId");

        migrationBuilder.CreateIndex(
            name: "ux_ieps_one_active",
            schema: "iep",
            table: "ieps",
            column: "StudentId",
            unique: true,
            filter: "\"Status\" = 'Active'");

        migrationBuilder.CreateIndex(
            name: "ux_ieps_one_draft",
            schema: "iep",
            table: "ieps",
            column: "StudentId",
            unique: true,
            filter: "\"Status\" = 'Draft'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_history",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_points",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_present_levels",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_objectives",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_goals",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "ieps",
            schema: "iep");
    }
}
