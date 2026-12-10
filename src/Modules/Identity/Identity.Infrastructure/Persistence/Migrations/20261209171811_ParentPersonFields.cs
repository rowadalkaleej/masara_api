using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209171811_ParentPersonFields : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AddressAdditionalNumber",
            schema: "identity",
            table: "users",
            type: "character varying(4)",
            maxLength: 4,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AddressBuildingNumber",
            schema: "identity",
            table: "users",
            type: "character varying(4)",
            maxLength: 4,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AddressCity",
            schema: "identity",
            table: "users",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AddressDistrict",
            schema: "identity",
            table: "users",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AddressPostalCode",
            schema: "identity",
            table: "users",
            type: "character varying(5)",
            maxLength: 5,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AddressShortCode",
            schema: "identity",
            table: "users",
            type: "character varying(8)",
            maxLength: 8,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AddressStreet",
            schema: "identity",
            table: "users",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AddressUnitNumber",
            schema: "identity",
            table: "users",
            type: "character varying(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AlternatePhone",
            schema: "identity",
            table: "users",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "EducationLevelId",
            schema: "identity",
            table: "users",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Employer",
            schema: "identity",
            table: "users",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FamilyNameAr",
            schema: "identity",
            table: "users",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FamilyNameEn",
            schema: "identity",
            table: "users",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FatherNameAr",
            schema: "identity",
            table: "users",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FatherNameEn",
            schema: "identity",
            table: "users",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FirstNameAr",
            schema: "identity",
            table: "users",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FirstNameEn",
            schema: "identity",
            table: "users",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "GrandfatherNameAr",
            schema: "identity",
            table: "users",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "GrandfatherNameEn",
            schema: "identity",
            table: "users",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "HomePhone",
            schema: "identity",
            table: "users",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "IdExpiryDate",
            schema: "identity",
            table: "users",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "IdIssueDate",
            schema: "identity",
            table: "users",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "IdType",
            schema: "identity",
            table: "users",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "NationalityId",
            schema: "identity",
            table: "users",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NormalizedPhone",
            schema: "identity",
            table: "users",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "WorkPhone",
            schema: "identity",
            table: "users",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ux_users_national_id",
            schema: "identity",
            table: "users",
            column: "NationalId",
            unique: true,
            filter: "\"NationalId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_users_normalized_phone",
            schema: "identity",
            table: "users",
            column: "NormalizedPhone",
            unique: true,
            filter: "\"NormalizedPhone\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_users_national_id",
            schema: "identity",
            table: "users");

        migrationBuilder.DropIndex(
            name: "ux_users_normalized_phone",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AddressAdditionalNumber",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AddressBuildingNumber",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AddressCity",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AddressDistrict",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AddressPostalCode",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AddressShortCode",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AddressStreet",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AddressUnitNumber",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "AlternatePhone",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "EducationLevelId",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "Employer",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "FamilyNameAr",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "FamilyNameEn",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "FatherNameAr",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "FatherNameEn",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "FirstNameAr",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "FirstNameEn",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "GrandfatherNameAr",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "GrandfatherNameEn",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "HomePhone",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "IdExpiryDate",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "IdIssueDate",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "IdType",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "NationalityId",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "NormalizedPhone",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "WorkPhone",
            schema: "identity",
            table: "users");
    }
}
