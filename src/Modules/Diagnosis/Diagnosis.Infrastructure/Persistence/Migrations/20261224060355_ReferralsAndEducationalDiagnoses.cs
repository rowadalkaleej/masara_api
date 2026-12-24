using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224060355_ReferralsAndEducationalDiagnoses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "diagnosis");

        migrationBuilder.CreateTable(
            name: "referrals",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Report = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SentBy = table.Column<Guid>(type: "uuid", nullable: false),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DeclineReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_referrals", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "educational_diagnoses",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                ReferralId = table.Column<Guid>(type: "uuid", nullable: false),
                Purpose = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                StartedBy = table.Column<Guid>(type: "uuid", nullable: false),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                TellGuardian = table.Column<bool>(type: "boolean", nullable: true),
                TellGuardianBy = table.Column<Guid>(type: "uuid", nullable: true),
                TellGuardianAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_educational_diagnoses", x => x.Id);
                table.ForeignKey(
                    name: "FK_educational_diagnoses_referrals_ReferralId",
                    column: x => x.ReferralId,
                    principalSchema: "diagnosis",
                    principalTable: "referrals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "consents_on_file",
            schema: "diagnosis",
            columns: table => new
            {
                EducationalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                ConsentDate = table.Column<DateOnly>(type: "date", nullable: false),
                FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                RecordedBy = table.Column<Guid>(type: "uuid", nullable: false),
                RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_consents_on_file", x => x.EducationalDiagnosisId);
                table.ForeignKey(
                    name: "FK_consents_on_file_educational_diagnoses_EducationalDiagnosis~",
                    column: x => x.EducationalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "educational_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_one_open",
            schema: "diagnosis",
            table: "educational_diagnoses",
            column: "StudentId",
            unique: true,
            filter: "\"State\" = 'InProgress'");

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_ReferralId",
            schema: "diagnosis",
            table: "educational_diagnoses",
            column: "ReferralId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_referrals_SentBy_SentAt",
            schema: "diagnosis",
            table: "referrals",
            columns: new[] { "SentBy", "SentAt" });

        migrationBuilder.CreateIndex(
            name: "IX_referrals_State_SentAt",
            schema: "diagnosis",
            table: "referrals",
            columns: new[] { "State", "SentAt" });

        migrationBuilder.CreateIndex(
            name: "IX_referrals_StudentId_SentAt",
            schema: "diagnosis",
            table: "referrals",
            columns: new[] { "StudentId", "SentAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "consents_on_file",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "educational_diagnoses",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "referrals",
            schema: "diagnosis");
    }
}
