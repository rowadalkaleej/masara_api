using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227154946_ClassSchedules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "DayOrder",
            schema: "iep",
            table: "iep_sessions",
            type: "integer",
            nullable: true);

        // Those that have a day already get an order too, so that a new one goes after them. The deferred check of the numbers is over before the table
        // changes again.
        migrationBuilder.Sql(
            """
            UPDATE iep.iep_sessions s SET "DayOrder" = o.place
                FROM (SELECT "Id", row_number() OVER (PARTITION BY COALESCE("SubstituteId", "ProviderId"), "PlannedDate" ORDER BY "Id") AS place
                    FROM iep.iep_sessions WHERE "PlannedDate" IS NOT NULL) o
                WHERE o."Id" = s."Id";
            SET CONSTRAINTS ALL IMMEDIATE;
            """);

        migrationBuilder.CreateTable(
            name: "class_schedule_places",
            schema: "iep",
            columns: table => new
            {
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                RoomId = table.Column<Guid>(type: "uuid", nullable: true),
                Priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                DayOrder = table.Column<int>(type: "integer", nullable: false),
                PlacedBy = table.Column<Guid>(type: "uuid", nullable: false),
                PlacedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_class_schedule_places", x => x.SessionId);
                table.CheckConstraint("ck_class_schedule_places_order", "\"DayOrder\" > 0");
                table.ForeignKey(
                    name: "FK_class_schedule_places_iep_sessions_SessionId",
                    column: x => x.SessionId,
                    principalSchema: "iep",
                    principalTable: "iep_sessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_class_schedule_places_rooms_RoomId",
                    column: x => x.RoomId,
                    principalSchema: "iep",
                    principalTable: "rooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "class_schedules",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                FirstDay = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_class_schedules", x => x.Id);
                table.CheckConstraint("ck_class_schedules_approved", "(\"Status\" = 'Approved') = (\"ApprovedAt\" IS NOT NULL) AND (\"ApprovedBy\" IS NULL) = (\"ApprovedAt\" IS NULL)");
            });

        migrationBuilder.CreateTable(
            name: "class_schedule_changes",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ClassScheduleId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ChangedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                OrderedDay = table.Column<DateOnly>(type: "date", nullable: true),
                SessionId = table.Column<Guid>(type: "uuid", nullable: true),
                StudentId = table.Column<Guid>(type: "uuid", nullable: true),
                ServiceNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ServiceNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                SessionNumber = table.Column<int>(type: "integer", nullable: true),
                DayBefore = table.Column<DateOnly>(type: "date", nullable: true),
                RoomBefore = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                PriorityBefore = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                DayAfter = table.Column<DateOnly>(type: "date", nullable: true),
                RoomAfter = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                PriorityAfter = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_class_schedule_changes", x => x.Id);
                table.CheckConstraint("ck_class_schedule_changes_kind", "(\"Kind\" = 'OrderChanged') = (\"OrderedDay\" IS NOT NULL) AND num_nonnulls(\"SessionId\", \"StudentId\", \"ServiceNameAr\", \"ServiceNameEn\", \"SessionNumber\", \"PriorityBefore\", \"PriorityAfter\") = CASE WHEN \"Kind\" = 'OrderChanged' THEN 0 ELSE 7 END AND (\"DayBefore\" IS NOT NULL OR \"RoomBefore\" IS NULL) AND (\"DayAfter\" IS NOT NULL OR \"RoomAfter\" IS NULL)");
                table.ForeignKey(
                    name: "FK_class_schedule_changes_class_schedules_ClassScheduleId",
                    column: x => x.ClassScheduleId,
                    principalSchema: "iep",
                    principalTable: "class_schedules",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_HeldDate",
            schema: "iep",
            table: "iep_sessions",
            column: "HeldDate",
            filter: "\"PlannedDate\" IS NULL AND \"HeldDate\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_PlannedDate",
            schema: "iep",
            table: "iep_sessions",
            column: "PlannedDate",
            filter: "\"PlannedDate\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_day",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"PlannedDate\" IS NOT NULL OR (\"RoomId\" IS NULL AND \"DayOrder\" IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_day_order",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"DayOrder\" > 0");

        migrationBuilder.CreateIndex(
            name: "IX_class_schedule_changes_ClassScheduleId_ChangedAt",
            schema: "iep",
            table: "class_schedule_changes",
            columns: new[] { "ClassScheduleId", "ChangedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_class_schedule_places_BranchId_Day",
            schema: "iep",
            table: "class_schedule_places",
            columns: new[] { "BranchId", "Day" });

        migrationBuilder.CreateIndex(
            name: "IX_class_schedule_places_RoomId",
            schema: "iep",
            table: "class_schedule_places",
            column: "RoomId");

        migrationBuilder.CreateIndex(
            name: "ux_class_schedules_week",
            schema: "iep",
            table: "class_schedules",
            columns: new[] { "BranchId", "FirstDay" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "class_schedule_changes",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "class_schedule_places",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "class_schedules",
            schema: "iep");

        migrationBuilder.DropIndex(
            name: "IX_iep_sessions_HeldDate",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropIndex(
            name: "IX_iep_sessions_PlannedDate",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_day",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_day_order",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "DayOrder",
            schema: "iep",
            table: "iep_sessions");
    }
}
