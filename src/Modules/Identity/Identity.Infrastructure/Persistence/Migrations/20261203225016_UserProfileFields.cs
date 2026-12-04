using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261203225016_UserProfileFields : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "EmployeeCode",
            schema: "identity",
            table: "users",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FullNameEn",
            schema: "identity",
            table: "users",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "Gender",
            schema: "identity",
            table: "users",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "HireDate",
            schema: "identity",
            table: "users",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "JobTitle",
            schema: "identity",
            table: "users",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NationalId",
            schema: "identity",
            table: "users",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Qualification",
            schema: "identity",
            table: "users",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ux_users_employee_code",
            schema: "identity",
            table: "users",
            column: "EmployeeCode",
            unique: true,
            filter: "\"EmployeeCode\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_users_employee_code",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "EmployeeCode",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "FullNameEn",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "Gender",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "HireDate",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "JobTitle",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "NationalId",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "Qualification",
            schema: "identity",
            table: "users");
    }
}
