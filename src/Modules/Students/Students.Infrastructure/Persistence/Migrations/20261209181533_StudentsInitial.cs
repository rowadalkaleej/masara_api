using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209181533_StudentsInitial : Migration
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
            name: "families",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyCardNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                HeadUserId = table.Column<Guid>(type: "uuid", nullable: true),
                MembersCount = table.Column<int>(type: "integer", nullable: true),
                SonsCount = table.Column<int>(type: "integer", nullable: true),
                DaughtersCount = table.Column<int>(type: "integer", nullable: true),
                HousingType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                IncomeLevel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                ParentsRelated = table.Column<bool>(type: "boolean", nullable: true),
                ParentsRelationText = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                HasFamilyProblems = table.Column<bool>(type: "boolean", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                AddressAdditionalNumber = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                AddressBuildingNumber = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                AddressCity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                AddressDistrict = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                AddressPostalCode = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                AddressShortCode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                AddressStreet = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                AddressUnitNumber = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_families", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "general_grades",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                MinPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                Points = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_general_grades", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "mastery_levels",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                MinPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_mastery_levels", x => x.Id);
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
                    name: "FK_students_families_FamilyId",
                    column: x => x.FamilyId,
                    principalSchema: "students",
                    principalTable: "families",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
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
            name: "enrolments",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                GradeId = table.Column<Guid>(type: "uuid", nullable: false),
                GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: true),
                StartTermId = table.Column<Guid>(type: "uuid", nullable: false),
                EndTermId = table.Column<Guid>(type: "uuid", nullable: true),
                StudySystem = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_enrolments", x => x.Id);
                table.ForeignKey(
                    name: "FK_enrolments_students_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "student_guardians",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Relation = table.Column<short>(type: "smallint", nullable: false),
                RelationOther = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                KinshipDegree = table.Column<int>(type: "integer", nullable: false),
                HasAccess = table.Column<bool>(type: "boolean", nullable: false),
                IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                IsLegalGuardian = table.Column<bool>(type: "boolean", nullable: false),
                IsEmergencyContact = table.Column<bool>(type: "boolean", nullable: false),
                LivesWithStudent = table.Column<bool>(type: "boolean", nullable: true),
                IsAlive = table.Column<bool>(type: "boolean", nullable: false),
                Priority = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_guardians", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_guardians_students_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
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

        migrationBuilder.CreateTable(
            name: "student_relatives",
            schema: "students",
            columns: table => new
            {
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                RelativeStudentId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_relatives", x => new { x.StudentId, x.RelativeStudentId });
                table.CheckConstraint("ck_student_relatives_order", "\"StudentId\" < \"RelativeStudentId\"");
                table.ForeignKey(
                    name: "FK_student_relatives_students_RelativeStudentId",
                    column: x => x.RelativeStudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_student_relatives_students_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "subject_scores",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ComponentId = table.Column<Guid>(type: "uuid", nullable: false),
                Mark = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                IsAbsent = table.Column<bool>(type: "boolean", nullable: false),
                IsExempt = table.Column<bool>(type: "boolean", nullable: false),
                EnrolmentId = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                GradeSubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                TermId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                EnteredBy = table.Column<Guid>(type: "uuid", nullable: true),
                EnteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_subject_scores", x => x.Id);
                table.ForeignKey(
                    name: "FK_subject_scores_enrolments_EnrolmentId",
                    column: x => x.EnrolmentId,
                    principalSchema: "students",
                    principalTable: "enrolments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_subject_scores_students_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "subject_term_levels",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Period = table.Column<int>(type: "integer", nullable: false),
                MasteryLevelId = table.Column<Guid>(type: "uuid", nullable: true),
                EnrolmentId = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                GradeSubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                TermId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                EnteredBy = table.Column<Guid>(type: "uuid", nullable: true),
                EnteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_subject_term_levels", x => x.Id);
                table.ForeignKey(
                    name: "FK_subject_term_levels_enrolments_EnrolmentId",
                    column: x => x.EnrolmentId,
                    principalSchema: "students",
                    principalTable: "enrolments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_subject_term_levels_mastery_levels_MasteryLevelId",
                    column: x => x.MasteryLevelId,
                    principalSchema: "students",
                    principalTable: "mastery_levels",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_subject_term_levels_students_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "year_results",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                EnrolmentId = table.Column<Guid>(type: "uuid", nullable: false),
                ConductMark = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                AttendanceNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                TotalWeighted = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                Average = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                Gpa = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: true),
                GeneralGradeId = table.Column<Guid>(type: "uuid", nullable: true),
                Result = table.Column<short>(type: "smallint", nullable: true),
                Session = table.Column<int>(type: "integer", nullable: true),
                GeneralNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                IssuedOn = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_year_results", x => x.Id);
                table.ForeignKey(
                    name: "FK_year_results_enrolments_EnrolmentId",
                    column: x => x.EnrolmentId,
                    principalSchema: "students",
                    principalTable: "enrolments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_year_results_general_grades_GeneralGradeId",
                    column: x => x.GeneralGradeId,
                    principalSchema: "students",
                    principalTable: "general_grades",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_year_results_students_StudentId",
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
            name: "IX_enrolments_BranchId_AcademicYearId_GroupId",
            schema: "students",
            table: "enrolments",
            columns: new[] { "BranchId", "AcademicYearId", "GroupId" });

        migrationBuilder.CreateIndex(
            name: "IX_enrolments_GradeId",
            schema: "students",
            table: "enrolments",
            column: "GradeId");

        migrationBuilder.CreateIndex(
            name: "IX_enrolments_ProgramId",
            schema: "students",
            table: "enrolments",
            column: "ProgramId");

        migrationBuilder.CreateIndex(
            name: "IX_enrolments_StudentId_AcademicYearId",
            schema: "students",
            table: "enrolments",
            columns: new[] { "StudentId", "AcademicYearId" });

        migrationBuilder.CreateIndex(
            name: "IX_families_FamilyCardNumber",
            schema: "students",
            table: "families",
            column: "FamilyCardNumber",
            unique: true,
            filter: "\"FamilyCardNumber\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_families_HeadUserId",
            schema: "students",
            table: "families",
            column: "HeadUserId");

        migrationBuilder.CreateIndex(
            name: "IX_general_grades_Code",
            schema: "students",
            table: "general_grades",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_mastery_levels_Code",
            schema: "students",
            table: "mastery_levels",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_nationalities_Code",
            schema: "students",
            table: "nationalities",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_student_guardians_StudentId_UserId",
            schema: "students",
            table: "student_guardians",
            columns: new[] { "StudentId", "UserId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_student_guardians_UserId",
            schema: "students",
            table: "student_guardians",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "ux_student_guardians_primary",
            schema: "students",
            table: "student_guardians",
            column: "StudentId",
            unique: true,
            filter: "\"IsPrimary\"");

        migrationBuilder.CreateIndex(
            name: "IX_student_previous_schools_StudentId_Sequence",
            schema: "students",
            table: "student_previous_schools",
            columns: new[] { "StudentId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "IX_student_relatives_RelativeStudentId",
            schema: "students",
            table: "student_relatives",
            column: "RelativeStudentId");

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

        migrationBuilder.CreateIndex(
            name: "IX_subject_scores_EnrolmentId_GradeSubjectId_ComponentId",
            schema: "students",
            table: "subject_scores",
            columns: new[] { "EnrolmentId", "GradeSubjectId", "ComponentId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_subject_scores_GradeSubjectId_TermId",
            schema: "students",
            table: "subject_scores",
            columns: new[] { "GradeSubjectId", "TermId" });

        migrationBuilder.CreateIndex(
            name: "IX_subject_scores_StudentId_TermId",
            schema: "students",
            table: "subject_scores",
            columns: new[] { "StudentId", "TermId" });

        migrationBuilder.CreateIndex(
            name: "IX_subject_term_levels_EnrolmentId_GradeSubjectId_TermId_Period",
            schema: "students",
            table: "subject_term_levels",
            columns: new[] { "EnrolmentId", "GradeSubjectId", "TermId", "Period" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_subject_term_levels_GradeSubjectId_TermId",
            schema: "students",
            table: "subject_term_levels",
            columns: new[] { "GradeSubjectId", "TermId" });

        migrationBuilder.CreateIndex(
            name: "IX_subject_term_levels_MasteryLevelId",
            schema: "students",
            table: "subject_term_levels",
            column: "MasteryLevelId");

        migrationBuilder.CreateIndex(
            name: "IX_subject_term_levels_StudentId_TermId",
            schema: "students",
            table: "subject_term_levels",
            columns: new[] { "StudentId", "TermId" });

        migrationBuilder.CreateIndex(
            name: "IX_year_results_EnrolmentId",
            schema: "students",
            table: "year_results",
            column: "EnrolmentId");

        migrationBuilder.CreateIndex(
            name: "IX_year_results_GeneralGradeId",
            schema: "students",
            table: "year_results",
            column: "GeneralGradeId");

        migrationBuilder.CreateIndex(
            name: "IX_year_results_StudentId_AcademicYearId",
            schema: "students",
            table: "year_results",
            columns: new[] { "StudentId", "AcademicYearId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "education_levels",
            schema: "students");

        migrationBuilder.DropTable(
            name: "student_guardians",
            schema: "students");

        migrationBuilder.DropTable(
            name: "student_previous_schools",
            schema: "students");

        migrationBuilder.DropTable(
            name: "student_relatives",
            schema: "students");

        migrationBuilder.DropTable(
            name: "subject_scores",
            schema: "students");

        migrationBuilder.DropTable(
            name: "subject_term_levels",
            schema: "students");

        migrationBuilder.DropTable(
            name: "year_results",
            schema: "students");

        migrationBuilder.DropTable(
            name: "mastery_levels",
            schema: "students");

        migrationBuilder.DropTable(
            name: "enrolments",
            schema: "students");

        migrationBuilder.DropTable(
            name: "general_grades",
            schema: "students");

        migrationBuilder.DropTable(
            name: "students",
            schema: "students");

        migrationBuilder.DropTable(
            name: "families",
            schema: "students");

        migrationBuilder.DropTable(
            name: "nationalities",
            schema: "students");

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }
}
