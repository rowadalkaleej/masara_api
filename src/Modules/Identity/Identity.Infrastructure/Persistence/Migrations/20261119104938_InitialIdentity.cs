using System;
using System.Net;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261119104938_InitialIdentity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "identity");

        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

        migrationBuilder.CreateTable(
            name: "security_events",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "text", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetUserId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ScopeType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                ScopeId = table.Column<Guid>(type: "uuid", nullable: true),
                SessionId = table.Column<Guid>(type: "uuid", nullable: true),
                IpAddress = table.Column<IPAddress>(type: "inet", nullable: true),
                UserAgent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                Details = table.Column<string>(type: "jsonb", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_security_events", x => x.Id);
                table.CheckConstraint("ck_security_events_type", "\"Type\" IN ('LoginSucceeded', 'LoginFailed', 'LoggedOut', 'SessionRevoked', 'AccountLockedOut', 'PasswordChanged', 'PasswordResetRequested', 'PasswordResetCompleted', 'PasswordResetByAdmin', 'UserCreated', 'UserActivated', 'UserDeactivated', 'RoleAssigned', 'RoleUnassigned', 'RolePermissionsChanged', 'RoleCreated', 'RoleDeactivated', 'AccessRevokedByAdmin')");
            });

        migrationBuilder.CreateTable(
            name: "users",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FullName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ProfileImageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                PreferredLanguage = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                DeactivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DeactivatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                MustChangePassword = table.Column<bool>(type: "boolean", nullable: false),
                AccessStamp = table.Column<Guid>(type: "uuid", nullable: false),
                LastSignInAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                UserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                NormalizedUserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                EmailConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                PasswordHash = table.Column<string>(type: "text", nullable: true),
                SecurityStamp = table.Column<string>(type: "text", nullable: false),
                ConcurrencyStamp = table.Column<string>(type: "text", nullable: false),
                PhoneNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                PhoneNumberConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                TwoFactorEnabled = table.Column<bool>(type: "boolean", nullable: false),
                LockoutEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LockoutEnabled = table.Column<bool>(type: "boolean", nullable: false),
                AccessFailedCount = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_users", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "user_claims",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                ClaimType = table.Column<string>(type: "text", nullable: true),
                ClaimValue = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_claims", x => x.Id);
                table.ForeignKey(
                    name: "FK_user_claims_users_UserId",
                    column: x => x.UserId,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "user_logins",
            schema: "identity",
            columns: table => new
            {
                LoginProvider = table.Column<string>(type: "text", nullable: false),
                ProviderKey = table.Column<string>(type: "text", nullable: false),
                ProviderDisplayName = table.Column<string>(type: "text", nullable: true),
                UserId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_logins", x => new { x.LoginProvider, x.ProviderKey });
                table.ForeignKey(
                    name: "FK_user_logins_users_UserId",
                    column: x => x.UserId,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "user_sessions",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                RefreshTokenHash = table.Column<byte[]>(type: "bytea", nullable: false),
                PreviousTokenHash = table.Column<byte[]>(type: "bytea", nullable: true),
                SecurityStamp = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                IdleExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AbsoluteExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                IpAddress = table.Column<IPAddress>(type: "inet", nullable: true),
                UserAgent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RevokedBy = table.Column<Guid>(type: "uuid", nullable: true),
                RevokeReason = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_sessions", x => x.Id);
                table.CheckConstraint("ck_user_sessions_revoke_reason", "\"RevokeReason\" IS NULL OR \"RevokeReason\" IN ('SignOut', 'ByUser', 'ByAdmin', 'PasswordChanged', 'UserDeactivated', 'RefreshReused', 'BranchAccessLost')");
                table.ForeignKey(
                    name: "FK_user_sessions_users_UserId",
                    column: x => x.UserId,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "user_tokens",
            schema: "identity",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                LoginProvider = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_tokens", x => new { x.UserId, x.LoginProvider, x.Name });
                table.ForeignKey(
                    name: "FK_user_tokens_users_UserId",
                    column: x => x.UserId,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_security_events_ActorUserId_OccurredAt",
            schema: "identity",
            table: "security_events",
            columns: new[] { "ActorUserId", "OccurredAt" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "IX_security_events_OccurredAt",
            schema: "identity",
            table: "security_events",
            column: "OccurredAt",
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "IX_security_events_ScopeType_ScopeId_OccurredAt",
            schema: "identity",
            table: "security_events",
            columns: new[] { "ScopeType", "ScopeId", "OccurredAt" },
            descending: new[] { false, false, true });

        migrationBuilder.CreateIndex(
            name: "IX_security_events_TargetUserId_OccurredAt",
            schema: "identity",
            table: "security_events",
            columns: new[] { "TargetUserId", "OccurredAt" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "IX_security_events_Type_OccurredAt",
            schema: "identity",
            table: "security_events",
            columns: new[] { "Type", "OccurredAt" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "IX_user_claims_UserId",
            schema: "identity",
            table: "user_claims",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_user_logins_UserId",
            schema: "identity",
            table: "user_logins",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_AbsoluteExpiresAt",
            schema: "identity",
            table: "user_sessions",
            column: "AbsoluteExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_FamilyId",
            schema: "identity",
            table: "user_sessions",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_PreviousTokenHash",
            schema: "identity",
            table: "user_sessions",
            column: "PreviousTokenHash");

        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_RefreshTokenHash",
            schema: "identity",
            table: "user_sessions",
            column: "RefreshTokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_UserId_RevokedAt",
            schema: "identity",
            table: "user_sessions",
            columns: new[] { "UserId", "RevokedAt" });

        migrationBuilder.CreateIndex(
            name: "ix_users_full_name_trgm",
            schema: "identity",
            table: "users",
            column: "FullName")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "ix_users_is_active",
            schema: "identity",
            table: "users",
            column: "IsActive");

        migrationBuilder.CreateIndex(
            name: "ix_users_normalized_email_trgm",
            schema: "identity",
            table: "users",
            column: "NormalizedEmail")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "UserNameIndex",
            schema: "identity",
            table: "users",
            column: "NormalizedUserName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_users_normalized_email",
            schema: "identity",
            table: "users",
            column: "NormalizedEmail",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "security_events",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "user_claims",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "user_logins",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "user_sessions",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "user_tokens",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "users",
            schema: "identity");

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }
}
