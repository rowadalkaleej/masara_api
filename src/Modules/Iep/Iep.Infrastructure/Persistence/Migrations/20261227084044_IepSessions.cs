using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227084044_IepSessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ExtraSessions",
            schema: "iep",
            table: "iep_session_services",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "iep_sessions",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SessionServiceId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                ProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                Minutes = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                PlannedDate = table.Column<DateOnly>(type: "date", nullable: true),
                RoomId = table.Column<Guid>(type: "uuid", nullable: true),
                Priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_sessions", x => x.Id);
                table.CheckConstraint("ck_iep_sessions_numbers", "\"Number\" > 0 AND \"Minutes\" > 0");
                table.ForeignKey(
                    name: "FK_iep_sessions_iep_session_services_SessionServiceId",
                    column: x => x.SessionServiceId,
                    principalSchema: "iep",
                    principalTable: "iep_session_services",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_iep_sessions_rooms_RoomId",
                    column: x => x.RoomId,
                    principalSchema: "iep",
                    principalTable: "rooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_session_services_extra",
            schema: "iep",
            table: "iep_session_services",
            sql: "\"ExtraSessions\" >= 0 AND (\"ExtraSessions\" = 0 OR \"TotalByHand\" IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_ProviderId",
            schema: "iep",
            table: "iep_sessions",
            column: "ProviderId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_RoomId",
            schema: "iep",
            table: "iep_sessions",
            column: "RoomId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_SessionServiceId_PlannedDate",
            schema: "iep",
            table: "iep_sessions",
            columns: new[] { "SessionServiceId", "PlannedDate" });

        // A service has a number once. Checked when the transaction ends: renumbering gives a number to one row before the other lets go of it.
        migrationBuilder.Sql(
            "ALTER TABLE iep.iep_sessions ADD CONSTRAINT ux_iep_sessions_number UNIQUE (\"SessionServiceId\", \"Number\") DEFERRABLE INITIALLY DEFERRED;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_sessions",
            schema: "iep");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_session_services_extra",
            schema: "iep",
            table: "iep_session_services");

        migrationBuilder.DropColumn(
            name: "ExtraSessions",
            schema: "iep",
            table: "iep_session_services");
    }
}
