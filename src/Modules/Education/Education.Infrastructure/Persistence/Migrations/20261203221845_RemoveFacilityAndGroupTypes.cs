using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261203221845_RemoveFacilityAndGroupTypes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_groups_GroupTypeId",
            schema: "education",
            table: "groups");

        migrationBuilder.DropIndex(
            name: "IX_facilities_FacilityTypeId",
            schema: "education",
            table: "facilities");

        migrationBuilder.DropColumn(
            name: "GroupTypeId",
            schema: "education",
            table: "groups");

        migrationBuilder.DropColumn(
            name: "FacilityTypeId",
            schema: "education",
            table: "facilities");

        // lotfi removed facility types and group types from the application (2026-12-03). History stays in
        // shared.audit_logs; the definitions, their link rows and their seed markers go.
        const string types = "('education.facility_type', 'education.group_type')";
        migrationBuilder.Sql($"""
            DELETE FROM education.definition_links WHERE "SourceType" IN {types} OR "TargetType" IN {types};
            DELETE FROM education.definitions WHERE "Type" IN {types};
            DELETE FROM education.definition_seed_markers WHERE "Type" IN {types};
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "GroupTypeId",
            schema: "education",
            table: "groups",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "FacilityTypeId",
            schema: "education",
            table: "facilities",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_groups_GroupTypeId",
            schema: "education",
            table: "groups",
            column: "GroupTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_facilities_FacilityTypeId",
            schema: "education",
            table: "facilities",
            column: "FacilityTypeId");
    }
}
