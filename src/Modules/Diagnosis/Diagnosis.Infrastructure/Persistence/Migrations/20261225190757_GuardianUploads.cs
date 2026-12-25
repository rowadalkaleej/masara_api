using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225190757_GuardianUploads : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "MedicalFileId",
            schema: "diagnosis",
            table: "medical_file_openings",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "GuardianUploadId",
            schema: "diagnosis",
            table: "medical_file_openings",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "guardian_uploads",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                UploadedBy = table.Column<Guid>(type: "uuid", nullable: false),
                UploadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AcceptedBy = table.Column<Guid>(type: "uuid", nullable: true),
                AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                MedicalFileId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_guardian_uploads", x => x.Id);
                table.ForeignKey(
                    name: "FK_guardian_uploads_medical_files_MedicalFileId",
                    column: x => x.MedicalFileId,
                    principalSchema: "diagnosis",
                    principalTable: "medical_files",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_medical_file_openings_GuardianUploadId_OpenedAt",
            schema: "diagnosis",
            table: "medical_file_openings",
            columns: new[] { "GuardianUploadId", "OpenedAt" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_medical_file_openings_one_file",
            schema: "diagnosis",
            table: "medical_file_openings",
            sql: "num_nonnulls(\"MedicalFileId\", \"GuardianUploadId\") = 1");

        migrationBuilder.CreateIndex(
            name: "IX_guardian_uploads_MedicalFileId",
            schema: "diagnosis",
            table: "guardian_uploads",
            column: "MedicalFileId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_guardian_uploads_StudentId_UploadedAt",
            schema: "diagnosis",
            table: "guardian_uploads",
            columns: new[] { "StudentId", "UploadedAt" });

        migrationBuilder.AddForeignKey(
            name: "FK_medical_file_openings_guardian_uploads_GuardianUploadId",
            schema: "diagnosis",
            table: "medical_file_openings",
            column: "GuardianUploadId",
            principalSchema: "diagnosis",
            principalTable: "guardian_uploads",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_medical_file_openings_guardian_uploads_GuardianUploadId",
            schema: "diagnosis",
            table: "medical_file_openings");

        migrationBuilder.DropTable(
            name: "guardian_uploads",
            schema: "diagnosis");

        migrationBuilder.DropIndex(
            name: "IX_medical_file_openings_GuardianUploadId_OpenedAt",
            schema: "diagnosis",
            table: "medical_file_openings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_medical_file_openings_one_file",
            schema: "diagnosis",
            table: "medical_file_openings");

        // What was opened is gone with the uploads.
        migrationBuilder.Sql("""delete from diagnosis.medical_file_openings where "MedicalFileId" is null""");

        migrationBuilder.DropColumn(
            name: "GuardianUploadId",
            schema: "diagnosis",
            table: "medical_file_openings");

        migrationBuilder.AlterColumn<Guid>(
            name: "MedicalFileId",
            schema: "diagnosis",
            table: "medical_file_openings",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
