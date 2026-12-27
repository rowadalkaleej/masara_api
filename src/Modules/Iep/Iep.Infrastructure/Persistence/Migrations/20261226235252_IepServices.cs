using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226235252_IepServices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "iep_medical_support",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                StaffNote = table.Column<string>(type: "text", nullable: true),
                Medications = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_medical_support", x => x.IepId);
                table.ForeignKey(
                    name: "FK_iep_medical_support_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_session_services",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                ServiceId = table.Column<Guid>(type: "uuid", nullable: false),
                ServiceCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                ServiceNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ServiceNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                EntryMode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                SessionsPerWeek = table.Column<int>(type: "integer", nullable: false),
                SessionMinutes = table.Column<int>(type: "integer", nullable: false),
                IsGroup = table.Column<bool>(type: "boolean", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: true),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                TotalByHand = table.Column<int>(type: "integer", nullable: true),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_services", x => x.Id);
                table.CheckConstraint("ck_iep_session_services_dates", "\"EndDate\" >= \"StartDate\"");
                table.CheckConstraint("ck_iep_session_services_numbers", "\"SessionsPerWeek\" > 0 AND \"SessionMinutes\" > 0 AND \"TotalByHand\" > 0");
                table.ForeignKey(
                    name: "FK_iep_session_services_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_suggestions",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SuggestedBy = table.Column<Guid>(type: "uuid", nullable: false),
                SuggestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Reason = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_suggestions", x => x.Id);
                table.CheckConstraint("ck_iep_suggestions_decided", "(\"Status\" = 'Waiting') = (\"DecidedBy\" IS NULL) AND (\"DecidedBy\" IS NULL) = (\"DecidedAt\" IS NULL)");
                table.ForeignKey(
                    name: "FK_iep_suggestions_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_support_services",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                SuggestionId = table.Column<Guid>(type: "uuid", nullable: true),
                ServiceId = table.Column<Guid>(type: "uuid", nullable: false),
                ServiceCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                ServiceNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ServiceNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Goal = table.Column<string>(type: "text", nullable: false),
                Activities = table.Column<string>(type: "text", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: true),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                ResponsibleId = table.Column<Guid>(type: "uuid", nullable: false),
                OutsideCentre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_support_services", x => x.Id);
                table.CheckConstraint("ck_iep_support_services_added", "\"SuggestionId\" IS NOT NULL OR \"AddedAt\" IS NOT NULL");
                table.CheckConstraint("ck_iep_support_services_dates", "\"EndDate\" >= \"StartDate\"");
                table.ForeignKey(
                    name: "FK_iep_support_services_iep_suggestions_SuggestionId",
                    column: x => x.SuggestionId,
                    principalSchema: "iep",
                    principalTable: "iep_suggestions",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_iep_support_services_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_services_IepId",
            schema: "iep",
            table: "iep_session_services",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_services_ServiceId",
            schema: "iep",
            table: "iep_session_services",
            column: "ServiceId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_suggestions_IepId",
            schema: "iep",
            table: "iep_suggestions",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_support_services_IepId",
            schema: "iep",
            table: "iep_support_services",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_support_services_ServiceId",
            schema: "iep",
            table: "iep_support_services",
            column: "ServiceId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_support_services_SuggestionId",
            schema: "iep",
            table: "iep_support_services",
            column: "SuggestionId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_medical_support",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_session_services",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_support_services",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_suggestions",
            schema: "iep");
    }
}
