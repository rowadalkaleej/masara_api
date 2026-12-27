using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227004254_AccommodationsPlacementAndForms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PlacementKind",
            schema: "iep",
            table: "ieps",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "PlacementPeriodsPerWeek",
            schema: "iep",
            table: "ieps",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PlacementSharedActivities",
            schema: "iep",
            table: "ieps",
            type: "text",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "iep_accommodations",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                SuggestionId = table.Column<Guid>(type: "uuid", nullable: true),
                AccommodationId = table.Column<Guid>(type: "uuid", nullable: false),
                AccommodationCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                AccommodationNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                AccommodationNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_accommodations", x => x.Id);
                table.CheckConstraint("ck_iep_accommodations_added", "\"SuggestionId\" IS NOT NULL OR \"AddedAt\" IS NOT NULL");
                table.ForeignKey(
                    name: "FK_iep_accommodations_iep_suggestions_SuggestionId",
                    column: x => x.SuggestionId,
                    principalSchema: "iep",
                    principalTable: "iep_suggestions",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_iep_accommodations_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_class_timetables",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                AttachedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AttachedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReplacedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_class_timetables", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_class_timetables_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "iep_session_forms",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                SessionFormId = table.Column<Guid>(type: "uuid", nullable: false),
                SessionFormCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SessionFormNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                SessionFormNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_forms", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_session_forms_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_accommodation_subjects",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                IepAccommodationId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SubjectNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                SubjectNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_accommodation_subjects", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_accommodation_subjects_iep_accommodations_IepAccommodat~",
                    column: x => x.IepAccommodationId,
                    principalSchema: "iep",
                    principalTable: "iep_accommodations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_iep_accommodation_subjects_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_class_timetable_openings",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ClassTimetableId = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_class_timetable_openings", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_class_timetable_openings_iep_class_timetables_ClassTime~",
                    column: x => x.ClassTimetableId,
                    principalSchema: "iep",
                    principalTable: "iep_class_timetables",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_ieps_partial_inclusion",
            schema: "iep",
            table: "ieps",
            sql: "\"PlacementKind\" IS NOT DISTINCT FROM 'PartialInclusion' OR (\"PlacementPeriodsPerWeek\" IS NULL AND \"PlacementSharedActivities\" IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_iep_accommodation_subjects_IepAccommodationId_SubjectId",
            schema: "iep",
            table: "iep_accommodation_subjects",
            columns: new[] { "IepAccommodationId", "SubjectId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_accommodation_subjects_IepId",
            schema: "iep",
            table: "iep_accommodation_subjects",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_accommodation_subjects_SubjectId",
            schema: "iep",
            table: "iep_accommodation_subjects",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_accommodations_AccommodationId",
            schema: "iep",
            table: "iep_accommodations",
            column: "AccommodationId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_accommodations_IepId",
            schema: "iep",
            table: "iep_accommodations",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_accommodations_SuggestionId",
            schema: "iep",
            table: "iep_accommodations",
            column: "SuggestionId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_iep_accommodations_once",
            schema: "iep",
            table: "iep_accommodations",
            columns: new[] { "IepId", "AccommodationId" },
            unique: true,
            filter: "\"AddedAt\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_iep_class_timetable_openings_ClassTimetableId",
            schema: "iep",
            table: "iep_class_timetable_openings",
            column: "ClassTimetableId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_class_timetables_IepId",
            schema: "iep",
            table: "iep_class_timetables",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "ux_iep_class_timetables_one_current",
            schema: "iep",
            table: "iep_class_timetables",
            column: "IepId",
            unique: true,
            filter: "\"ReplacedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_forms_IepId_SessionFormId",
            schema: "iep",
            table: "iep_session_forms",
            columns: new[] { "IepId", "SessionFormId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_forms_SessionFormId",
            schema: "iep",
            table: "iep_session_forms",
            column: "SessionFormId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_accommodation_subjects",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_class_timetable_openings",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_session_forms",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_accommodations",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_class_timetables",
            schema: "iep");

        migrationBuilder.DropCheckConstraint(
            name: "ck_ieps_partial_inclusion",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "PlacementKind",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "PlacementPeriodsPerWeek",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "PlacementSharedActivities",
            schema: "iep",
            table: "ieps");
    }
}
