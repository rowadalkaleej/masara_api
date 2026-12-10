using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261210053625_RemoveFacilities : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // lotfi 2026-12-10 (plans/remove-facilities, Q2/Q3): no facility data is kept and its change history goes too.
        migrationBuilder.Sql("""DELETE FROM shared.audit_logs WHERE module = 'education' AND entity_name = 'Facility';""");

        migrationBuilder.DropForeignKey(
            name: "FK_groups_facilities_DefaultFacilityId",
            schema: "education",
            table: "groups");

        migrationBuilder.DropTable(
            name: "facilities",
            schema: "education");

        migrationBuilder.DropIndex(
            name: "IX_groups_DefaultFacilityId",
            schema: "education",
            table: "groups");

        migrationBuilder.DropColumn(
            name: "DefaultFacilityId",
            schema: "education",
            table: "groups");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "DefaultFacilityId",
            schema: "education",
            table: "groups",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "facilities",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AccessibilityFeatures = table.Column<int>(type: "integer", nullable: false),
                AccessibilityNotesAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                AccessibilityNotesEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                Building = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Capacity = table.Column<int>(type: "integer", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                EquipmentAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                EquipmentEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Floor = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Room = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false),
                UnavailableFrom = table.Column<DateOnly>(type: "date", nullable: true),
                UnavailableReasonAr = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                UnavailableReasonEn = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                UnavailableUntil = table.Column<DateOnly>(type: "date", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_facilities", x => x.Id);
                table.CheckConstraint("ck_facilities_capacity", "\"Capacity\" BETWEEN 1 AND 500");
                table.CheckConstraint("ck_facilities_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
            });

        migrationBuilder.CreateIndex(
            name: "IX_groups_DefaultFacilityId",
            schema: "education",
            table: "groups",
            column: "DefaultFacilityId");

        migrationBuilder.CreateIndex(
            name: "IX_facilities_BranchId_Code",
            schema: "education",
            table: "facilities",
            columns: new[] { "BranchId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_facilities_Status_UnavailableUntil",
            schema: "education",
            table: "facilities",
            columns: new[] { "Status", "UnavailableUntil" });

        migrationBuilder.AddForeignKey(
            name: "FK_groups_facilities_DefaultFacilityId",
            schema: "education",
            table: "groups",
            column: "DefaultFacilityId",
            principalSchema: "education",
            principalTable: "facilities",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
