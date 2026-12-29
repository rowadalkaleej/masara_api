using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>
/// The part "Photos, videos and files" of what a guardian may see is gone, so no IEP template selects it any more. The other parts of a template stay. The IEPs
/// that have it are changed by the Iep module.
/// </summary>
internal partial class _20261228215037_GuardianPartOfFilesGoes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE catalog.definitions
            SET "Attributes" = jsonb_set("Attributes", '{guardianSees}', ("Attributes" -> 'guardianSees') - 'PhotosVideosAndFiles')
            WHERE "Type" = 'catalog.iep_template' AND "Attributes" -> 'guardianSees' ? 'PhotosVideosAndFiles';
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Which templates had the part is not known any more.
    }
}
