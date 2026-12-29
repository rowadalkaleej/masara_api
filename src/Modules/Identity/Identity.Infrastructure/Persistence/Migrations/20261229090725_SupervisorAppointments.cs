using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261229090725_SupervisorAppointments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_security_events_type",
            schema: "identity",
            table: "security_events");

        migrationBuilder.CreateTable(
            name: "supervisor_appointments",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                AskedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AskedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_supervisor_appointments", x => x.Id);
                table.ForeignKey(
                    name: "FK_supervisor_appointments_users_UserId",
                    column: x => x.UserId,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_security_events_type",
            schema: "identity",
            table: "security_events",
            sql: "\"Type\" IN ('LoginSucceeded', 'LoginFailed', 'LoggedOut', 'SessionRevoked', 'AccountLockedOut', 'PasswordChanged', 'PasswordResetRequested', 'PasswordResetCompleted', 'PasswordResetByAdmin', 'UserCreated', 'UserActivated', 'UserDeactivated', 'RoleAssigned', 'RoleUnassigned', 'RolePermissionsChanged', 'RoleCreated', 'RoleDeactivated', 'AccessRevokedByAdmin', 'RoleActivated', 'RoleUpdated', 'SupervisorAppointmentAsked', 'SupervisorAppointmentApproved', 'SupervisorAppointmentDeclined', 'SupervisorAppointmentWithdrawn')");

        migrationBuilder.CreateIndex(
            name: "IX_supervisor_appointments_BranchId",
            schema: "identity",
            table: "supervisor_appointments",
            column: "BranchId");

        migrationBuilder.CreateIndex(
            name: "ux_supervisor_appointments_user_branch",
            schema: "identity",
            table: "supervisor_appointments",
            columns: new[] { "UserId", "BranchId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "supervisor_appointments",
            schema: "identity");

        // The constraint of before refuses these.
        migrationBuilder.Sql("DELETE FROM identity.security_events WHERE \"Type\" LIKE 'SupervisorAppointment%';");

        migrationBuilder.DropCheckConstraint(
            name: "ck_security_events_type",
            schema: "identity",
            table: "security_events");

        migrationBuilder.AddCheckConstraint(
            name: "ck_security_events_type",
            schema: "identity",
            table: "security_events",
            sql: "\"Type\" IN ('LoginSucceeded', 'LoginFailed', 'LoggedOut', 'SessionRevoked', 'AccountLockedOut', 'PasswordChanged', 'PasswordResetRequested', 'PasswordResetCompleted', 'PasswordResetByAdmin', 'UserCreated', 'UserActivated', 'UserDeactivated', 'RoleAssigned', 'RoleUnassigned', 'RolePermissionsChanged', 'RoleCreated', 'RoleDeactivated', 'AccessRevokedByAdmin', 'RoleActivated', 'RoleUpdated')");
    }
}
