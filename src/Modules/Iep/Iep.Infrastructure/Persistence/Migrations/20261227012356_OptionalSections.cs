using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227012356_OptionalSections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string[]>(
            name: "AddedSections",
            schema: "iep",
            table: "ieps",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.AddColumn<string>(
            name: "FamilyContactHow",
            schema: "iep",
            table: "ieps",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FamilyContactHowOften",
            schema: "iep",
            table: "ieps",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FamilyGuidance",
            schema: "iep",
            table: "ieps",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsFamilyActivityTaken",
            schema: "iep",
            table: "iep_objectives",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "iep_behaviours",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                Behaviour = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ResponsibleId = table.Column<Guid>(type: "uuid", nullable: false),
                Replacement = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                WhatToDo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: true),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_behaviours", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_behaviours_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_iep_behaviours_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_consultations",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                HeldOn = table.Column<DateOnly>(type: "date", nullable: false),
                Participants = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Topic = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Outcome = table.Column<string>(type: "text", nullable: true),
                Notes = table.Column<string>(type: "text", nullable: true),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CorrectedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CorrectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_consultations", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_consultations_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_family_practices",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                InstructionAr = table.Column<string>(type: "text", nullable: true),
                InstructionEn = table.Column<string>(type: "text", nullable: true),
                IsPrefilled = table.Column<bool>(type: "boolean", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_family_practices", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_family_practices_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_iep_family_practices_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_transitions",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ExpectedOn = table.Column<DateOnly>(type: "date", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_transitions", x => x.IepId);
                table.ForeignKey(
                    name: "FK_iep_transitions_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_behaviour_strategies",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                IepBehaviourId = table.Column<Guid>(type: "uuid", nullable: false),
                StrategyId = table.Column<Guid>(type: "uuid", nullable: false),
                StrategyCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                StrategyNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                StrategyNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_behaviour_strategies", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_behaviour_strategies_iep_behaviours_IepBehaviourId",
                    column: x => x.IepBehaviourId,
                    principalSchema: "iep",
                    principalTable: "iep_behaviours",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_iep_behaviour_strategies_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_transition_actions",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                ResponsibleId = table.Column<Guid>(type: "uuid", nullable: false),
                DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                DoneAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DoneBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_transition_actions", x => x.Id);
                table.CheckConstraint("ck_iep_transition_actions_done", "(\"DoneAt\" IS NULL) = (\"DoneBy\" IS NULL)");
                table.ForeignKey(
                    name: "FK_iep_transition_actions_iep_transitions_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "iep_transitions",
                    principalColumn: "IepId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_behaviour_strategies_IepBehaviourId_StrategyId",
            schema: "iep",
            table: "iep_behaviour_strategies",
            columns: new[] { "IepBehaviourId", "StrategyId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_behaviour_strategies_IepId",
            schema: "iep",
            table: "iep_behaviour_strategies",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_behaviour_strategies_StrategyId",
            schema: "iep",
            table: "iep_behaviour_strategies",
            column: "StrategyId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_behaviours_IepId",
            schema: "iep",
            table: "iep_behaviours",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_behaviours_ObjectiveId",
            schema: "iep",
            table: "iep_behaviours",
            column: "ObjectiveId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_consultations_IepId",
            schema: "iep",
            table: "iep_consultations",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_family_practices_IepId",
            schema: "iep",
            table: "iep_family_practices",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_family_practices_ObjectiveId",
            schema: "iep",
            table: "iep_family_practices",
            column: "ObjectiveId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_transition_actions_IepId",
            schema: "iep",
            table: "iep_transition_actions",
            column: "IepId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_behaviour_strategies",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_consultations",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_family_practices",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_transition_actions",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_behaviours",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_transitions",
            schema: "iep");

        migrationBuilder.DropColumn(
            name: "AddedSections",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "FamilyContactHow",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "FamilyContactHowOften",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "FamilyGuidance",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "IsFamilyActivityTaken",
            schema: "iep",
            table: "iep_objectives");
    }
}
