using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228221504_SessionsToReschedule : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_class_schedule_changes_kind",
            schema: "iep",
            table: "class_schedule_changes");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "HolderInDoubtSince",
            schema: "iep",
            table: "iep_sessions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "TeacherBeforeId",
            schema: "iep",
            table: "class_schedule_changes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_holder_in_doubt",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"HolderInDoubtSince\" IS NULL OR \"PlannedDate\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_class_schedule_changes_kind",
            schema: "iep",
            table: "class_schedule_changes",
            sql: "(\"Kind\" = 'OrderChanged') = (\"OrderedDay\" IS NOT NULL) AND num_nonnulls(\"SessionId\", \"StudentId\", \"ServiceNameAr\", \"ServiceNameEn\", \"SessionNumber\", \"PriorityBefore\", \"PriorityAfter\") = CASE WHEN \"Kind\" = 'OrderChanged' THEN 0 ELSE 7 END AND (\"DayBefore\" IS NOT NULL OR \"RoomBefore\" IS NULL) AND (\"DayAfter\" IS NOT NULL OR \"RoomAfter\" IS NULL) AND (\"Kind\" <> 'TeacherChanged' OR \"TeacherBeforeId\" IS NOT NULL) AND (\"Kind\" <> 'OrderChanged' OR \"TeacherBeforeId\" IS NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_holder_in_doubt",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_class_schedule_changes_kind",
            schema: "iep",
            table: "class_schedule_changes");

        migrationBuilder.DropColumn(
            name: "HolderInDoubtSince",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "TeacherBeforeId",
            schema: "iep",
            table: "class_schedule_changes");

        migrationBuilder.AddCheckConstraint(
            name: "ck_class_schedule_changes_kind",
            schema: "iep",
            table: "class_schedule_changes",
            sql: "(\"Kind\" = 'OrderChanged') = (\"OrderedDay\" IS NOT NULL) AND num_nonnulls(\"SessionId\", \"StudentId\", \"ServiceNameAr\", \"ServiceNameEn\", \"SessionNumber\", \"PriorityBefore\", \"PriorityAfter\") = CASE WHEN \"Kind\" = 'OrderChanged' THEN 0 ELSE 7 END AND (\"DayBefore\" IS NOT NULL OR \"RoomBefore\" IS NULL) AND (\"DayAfter\" IS NOT NULL OR \"RoomAfter\" IS NULL)");
    }
}
