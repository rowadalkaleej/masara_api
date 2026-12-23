using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261223231906_SplitSpecialEducationSupervisor : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // masara_docs issue 56: the one supervisor role acted in every branch, so it becomes the Head Supervisor. Its
        // row and key stay, and with them its holders and any permission an administrator changed; only the names
        // change. That frees the old name for the branch Supervisor role, which the seeder adds. Role names are
        // unique, so a custom role that already has the new name gives way. On a new database there is no row yet.
        migrationBuilder.Sql("""
            UPDATE identity.roles
            SET "NameEn" = "NameEn" || ' (custom)', "NormalizedName" = 'HEAD SPECIAL EDUCATION SUPERVISOR (CUSTOM)'
            WHERE "NormalizedName" = 'HEAD SPECIAL EDUCATION SUPERVISOR' AND "SystemKey" IS NULL;

            UPDATE identity.roles
            SET "NameAr" = 'المشرف العام للتربية الخاصة', "NameEn" = 'Head Special Education Supervisor',
                "NormalizedName" = 'HEAD SPECIAL EDUCATION SUPERVISOR'
            WHERE "SystemKey" = 'special_education_supervisor';

            -- Only after a rollback (Down): the branch role takes its name back.
            UPDATE identity.roles
            SET "NameEn" = 'Special Education Supervisor', "NormalizedName" = 'SPECIAL EDUCATION SUPERVISOR'
            WHERE "SystemKey" = 'branch_special_education_supervisor';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The branch role and its holders are kept, under another name: the release before does not know its key.
        migrationBuilder.Sql("""
            UPDATE identity.roles
            SET "NameEn" = 'Branch Special Education Supervisor', "NormalizedName" = 'BRANCH SPECIAL EDUCATION SUPERVISOR'
            WHERE "SystemKey" = 'branch_special_education_supervisor';

            UPDATE identity.roles
            SET "NameAr" = 'مشرف التربية الخاصة', "NameEn" = 'Special Education Supervisor',
                "NormalizedName" = 'SPECIAL EDUCATION SUPERVISOR'
            WHERE "SystemKey" = 'special_education_supervisor';
            """);
    }
}
