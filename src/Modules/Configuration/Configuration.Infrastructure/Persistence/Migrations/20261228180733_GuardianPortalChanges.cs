using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Configuration.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228180733_GuardianPortalChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "guardian_portal_changes",
            schema: "configuration",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                Change = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NoteAr = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                NoteEn = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ChangedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_guardian_portal_changes", x => x.Id);
                table.CheckConstraint("ck_guardian_portal_changes_change", "\"Change\" in ('Closed', 'NoteChanged', 'Opened')");
            });

        migrationBuilder.CreateIndex(
            name: "ux_guardian_portal_changes_number",
            schema: "configuration",
            table: "guardian_portal_changes",
            column: "Number",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "guardian_portal_changes",
            schema: "configuration");
    }
}
