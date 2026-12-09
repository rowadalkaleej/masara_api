using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209172750_StudentsInitial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "students");

        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

        migrationBuilder.CreateTable(
            name: "education_levels",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_education_levels", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "nationalities",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_nationalities", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "students",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                FullNameAr = table.Column<string>(type: "character varying(210)", maxLength: 210, nullable: false),
                FullNameEn = table.Column<string>(type: "character varying(210)", maxLength: 210, nullable: true),
                Gender = table.Column<short>(type: "smallint", nullable: false),
                NationalityId = table.Column<Guid>(type: "uuid", nullable: false),
                IdType = table.Column<short>(type: "smallint", nullable: false),
                IdNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                IdIssueDate = table.Column<DateOnly>(type: "date", nullable: true),
                IdExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                DateOfBirth = table.Column<DateOnly>(type: "date", nullable: false),
                BirthCity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                BirthRegion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                BirthCountryId = table.Column<Guid>(type: "uuid", nullable: true),
                PrimaryLanguage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                PrimaryLanguageOther = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Race = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                PhotoKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Mobile = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                HomePhone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                WorkPhone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                PoBox = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                PriorSchooling = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false),
                Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                AddressAdditionalNumber = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                AddressBuildingNumber = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                AddressCity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                AddressDistrict = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                AddressPostalCode = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                AddressShortCode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                AddressStreet = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                AddressUnitNumber = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                FamilyNameAr = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                FatherNameAr = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                FirstNameAr = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                GrandfatherNameAr = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                FamilyNameEn = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                FatherNameEn = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                FirstNameEn = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                GrandfatherNameEn = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                NoorEducationOffice = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                NoorFileStatus = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                NoorRecordStatus = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                NoorStudySystem = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                NoorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                PassportExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                PassportIssueDate = table.Column<DateOnly>(type: "date", nullable: true),
                PassportIssuePlace = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                PassportNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                CurrentEnvironment = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                GuardianObservations = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                HasFriendsOfSameAge = table.Column<bool>(type: "boolean", nullable: true),
                InterestsAndHobbies = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                LeisureActivities = table.Column<string[]>(type: "text[]", nullable: true),
                LivesWith = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                PreviousEnvironment = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                SocialResearchDate = table.Column<DateOnly>(type: "date", nullable: true),
                SocialResearcherName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                SiblingOrder = table.Column<int>(type: "integer", nullable: true),
                SocialWorkerObservations = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_students", x => x.Id);
                table.ForeignKey(
                    name: "FK_students_nationalities_BirthCountryId",
                    column: x => x.BirthCountryId,
                    principalSchema: "students",
                    principalTable: "nationalities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_students_nationalities_NationalityId",
                    column: x => x.NationalityId,
                    principalSchema: "students",
                    principalTable: "nationalities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "student_previous_schools",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                SchoolName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Location = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                CurriculumType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                LicenceNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Year = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                LastGrade = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Average = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_previous_schools", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_previous_schools_students_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_education_levels_Code",
            schema: "students",
            table: "education_levels",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_nationalities_Code",
            schema: "students",
            table: "nationalities",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_student_previous_schools_StudentId_Sequence",
            schema: "students",
            table: "student_previous_schools",
            columns: new[] { "StudentId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "IX_students_BirthCountryId",
            schema: "students",
            table: "students",
            column: "BirthCountryId");

        migrationBuilder.CreateIndex(
            name: "IX_students_BranchId_Status",
            schema: "students",
            table: "students",
            columns: new[] { "BranchId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_students_FamilyId",
            schema: "students",
            table: "students",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_students_FullNameAr",
            schema: "students",
            table: "students",
            column: "FullNameAr")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "IX_students_IdNumber",
            schema: "students",
            table: "students",
            column: "IdNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_students_NationalityId",
            schema: "students",
            table: "students",
            column: "NationalityId");

        migrationBuilder.CreateIndex(
            name: "IX_students_StudentNumber",
            schema: "students",
            table: "students",
            column: "StudentNumber",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "education_levels",
            schema: "students");

        migrationBuilder.DropTable(
            name: "student_previous_schools",
            schema: "students");

        migrationBuilder.DropTable(
            name: "students",
            schema: "students");

        migrationBuilder.DropTable(
            name: "nationalities",
            schema: "students");

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }
}
