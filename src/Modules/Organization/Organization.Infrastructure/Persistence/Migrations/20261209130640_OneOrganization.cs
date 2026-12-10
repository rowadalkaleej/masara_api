using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Organization.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209130640_OneOrganization : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_branches_companies_CompanyId",
            schema: "organization",
            table: "branches");

        migrationBuilder.DropTable(
            name: "companies",
            schema: "organization");

        migrationBuilder.DropIndex(
            name: "ix_branches_city",
            schema: "organization",
            table: "branches");

        migrationBuilder.DropIndex(
            name: "IX_branches_CompanyId_IsActive",
            schema: "organization",
            table: "branches");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "organization",
            table: "branches");

        migrationBuilder.CreateIndex(
            name: "ix_branches_city",
            schema: "organization",
            table: "branches",
            column: "City");

        migrationBuilder.CreateIndex(
            name: "IX_branches_IsActive",
            schema: "organization",
            table: "branches",
            column: "IsActive");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_branches_city",
            schema: "organization",
            table: "branches");

        migrationBuilder.DropIndex(
            name: "IX_branches_IsActive",
            schema: "organization",
            table: "branches");

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "organization",
            table: "branches",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.CreateTable(
            name: "companies",
            schema: "organization",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                LogoKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                PhoneNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_companies", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_branches_city",
            schema: "organization",
            table: "branches",
            columns: new[] { "CompanyId", "City" });

        migrationBuilder.CreateIndex(
            name: "IX_branches_CompanyId_IsActive",
            schema: "organization",
            table: "branches",
            columns: new[] { "CompanyId", "IsActive" });

        migrationBuilder.CreateIndex(
            name: "IX_companies_Code",
            schema: "organization",
            table: "companies",
            column: "Code",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_branches_companies_CompanyId",
            schema: "organization",
            table: "branches",
            column: "CompanyId",
            principalSchema: "organization",
            principalTable: "companies",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
