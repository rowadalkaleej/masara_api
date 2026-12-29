using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <summary>A file that is removed from a signed session is hidden and stays. Those that were removed before are gone. The way back removes the hidden ones: without the
/// mark they would be files of their sessions again.</summary>
internal partial class _20261229053943_RemovedSessionFilesKept : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RemovedAt",
            schema: "iep",
            table: "iep_session_files",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "RemovedBy",
            schema: "iep",
            table: "iep_session_files",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_session_files_removed",
            schema: "iep",
            table: "iep_session_files",
            sql: "(\"RemovedAt\" IS NULL) = (\"RemovedBy\" IS NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""DELETE FROM iep.iep_session_files WHERE "RemovedAt" IS NOT NULL;""");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_session_files_removed",
            schema: "iep",
            table: "iep_session_files");

        migrationBuilder.DropColumn(
            name: "RemovedAt",
            schema: "iep",
            table: "iep_session_files");

        migrationBuilder.DropColumn(
            name: "RemovedBy",
            schema: "iep",
            table: "iep_session_files");
    }
}
