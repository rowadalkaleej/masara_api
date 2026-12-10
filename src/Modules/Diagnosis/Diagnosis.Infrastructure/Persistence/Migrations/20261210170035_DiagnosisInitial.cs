using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261210170035_DiagnosisInitial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "diagnosis");

        migrationBuilder.CreateTable(
            name: "assessment_instruments",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                NameEn = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assessment_instruments", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "care_team_members",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Discipline = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                Role = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_care_team_members", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "diagnosis_categories",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_categories", x => x.Id);
                table.ForeignKey(
                    name: "FK_diagnosis_categories_diagnosis_categories_ParentId",
                    column: x => x.ParentId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_categories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "evaluations",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: true),
                Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                PreviousEvaluationId = table.Column<Guid>(type: "uuid", nullable: true),
                Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Summary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                ParentVisibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                StartedBy = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_evaluations", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "noor_categories",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_noor_categories", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "seed_markers",
            schema: "diagnosis",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_seed_markers", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "diagnoses",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                IsFormal = table.Column<bool>(type: "boolean", nullable: false),
                IsComposite = table.Column<bool>(type: "boolean", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Codes = table.Column<string>(type: "jsonb", nullable: false),
                Subtypes = table.Column<string>(type: "jsonb", nullable: false),
                Scales = table.Column<string>(type: "jsonb", nullable: false),
                Fields = table.Column<string>(type: "jsonb", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnoses", x => x.Id);
                table.ForeignKey(
                    name: "FK_diagnoses_diagnosis_categories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_categories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_sections",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EvaluationId = table.Column<Guid>(type: "uuid", nullable: false),
                Discipline = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                AssigneeId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Strengths = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                Weaknesses = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                ReturnReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SubmittedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_evaluation_sections", x => x.Id);
                table.ForeignKey(
                    name: "FK_evaluation_sections_evaluations_EvaluationId",
                    column: x => x.EvaluationId,
                    principalSchema: "diagnosis",
                    principalTable: "evaluations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "disability_profiles",
            schema: "diagnosis",
            columns: table => new
            {
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                NoorCategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                DisabilityCardNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                DisabilityCardExpiry = table.Column<DateOnly>(type: "date", nullable: true),
                FamilyHistory = table.Column<bool>(type: "boolean", nullable: true),
                FamilyHistoryRelation = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ChronicConditions = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_disability_profiles", x => x.StudentId);
                table.ForeignKey(
                    name: "FK_disability_profiles_noor_categories_NoorCategoryId",
                    column: x => x.NoorCategoryId,
                    principalSchema: "diagnosis",
                    principalTable: "noor_categories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "diagnosis_metrics",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: true),
                SkillId = table.Column<Guid>(type: "uuid", nullable: false),
                ScaleId = table.Column<Guid>(type: "uuid", nullable: true),
                Discipline = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                Respondent = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                Required = table.Column<bool>(type: "boolean", nullable: false),
                Threshold = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                HigherIsBetter = table.Column<bool>(type: "boolean", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_metrics", x => x.Id);
                table.ForeignKey(
                    name: "FK_diagnosis_metrics_diagnoses_DiagnosisId",
                    column: x => x.DiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "student_diagnoses",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                ClassificationSystem = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                ClassificationCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                DiagnosedOn = table.Column<DateOnly>(type: "date", nullable: true),
                SourceType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                SourceName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                SourceCity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                ProfessionalName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ProfessionalSpecialization = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ProfessionalLicence = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ReportNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ReportDate = table.Column<DateOnly>(type: "date", nullable: true),
                ReportLanguage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Recommendations = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                ReevaluateOn = table.Column<DateOnly>(type: "date", nullable: true),
                ReportValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                SubtypeIds = table.Column<string>(type: "jsonb", nullable: false),
                Severities = table.Column<string>(type: "jsonb", nullable: false),
                Values = table.Column<string>(type: "jsonb", nullable: false),
                Tests = table.Column<string>(type: "jsonb", nullable: false),
                PartOfIds = table.Column<string>(type: "jsonb", nullable: false),
                CausedById = table.Column<Guid>(type: "uuid", nullable: true),
                ReplacesId = table.Column<Guid>(type: "uuid", nullable: true),
                VerifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                VerifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                LastReminderOn = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnoses", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnoses_diagnoses_DiagnosisId",
                    column: x => x.DiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_items",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EvaluationId = table.Column<Guid>(type: "uuid", nullable: false),
                SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                SkillId = table.Column<Guid>(type: "uuid", nullable: false),
                SkillRevision = table.Column<int>(type: "integer", nullable: false),
                SkillCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                NameEn = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                ObservableBehaviorAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                ObservableBehaviorEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                HeadingId = table.Column<Guid>(type: "uuid", nullable: false),
                HeadingNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                HeadingNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ScaleId = table.Column<Guid>(type: "uuid", nullable: true),
                ScaleRevision = table.Column<int>(type: "integer", nullable: true),
                ScaleCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                Levels = table.Column<string>(type: "jsonb", nullable: false),
                Threshold = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                HigherIsBetter = table.Column<bool>(type: "boolean", nullable: false),
                Respondent = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                Required = table.Column<bool>(type: "boolean", nullable: false),
                IsCore = table.Column<bool>(type: "boolean", nullable: false),
                SourceDiagnosisIds = table.Column<string>(type: "jsonb", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                RemovedReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Staff = table.Column<string>(type: "jsonb", nullable: true),
                Parent = table.Column<string>(type: "jsonb", nullable: true),
                IsWeak = table.Column<bool>(type: "boolean", nullable: false),
                Decision = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Priority = table.Column<int>(type: "integer", nullable: true),
                DecisionNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_evaluation_items", x => x.Id);
                table.ForeignKey(
                    name: "FK_evaluation_items_evaluation_sections_SectionId",
                    column: x => x.SectionId,
                    principalSchema: "diagnosis",
                    principalTable: "evaluation_sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_evaluation_items_evaluations_EvaluationId",
                    column: x => x.EvaluationId,
                    principalSchema: "diagnosis",
                    principalTable: "evaluations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "student_diagnosis_attachments",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                UploadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UploadedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnosis_attachments", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnosis_attachments_student_diagnoses_StudentDiag~",
                    column: x => x.StudentDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "student_diagnosis_history",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                From = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                To = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ChangedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnosis_history", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnosis_history_student_diagnoses_StudentDiagnosi~",
                    column: x => x.StudentDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_assessment_instruments_Code",
            schema: "diagnosis",
            table: "assessment_instruments",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_care_team_members_StudentId_AcademicYearId_UserId_Disciplin~",
            schema: "diagnosis",
            table: "care_team_members",
            columns: new[] { "StudentId", "AcademicYearId", "UserId", "Discipline", "SubjectId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_care_team_members_UserId_AcademicYearId",
            schema: "diagnosis",
            table: "care_team_members",
            columns: new[] { "UserId", "AcademicYearId" });

        migrationBuilder.CreateIndex(
            name: "IX_diagnoses_CategoryId",
            schema: "diagnosis",
            table: "diagnoses",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_diagnoses_Code",
            schema: "diagnosis",
            table: "diagnoses",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_categories_Code",
            schema: "diagnosis",
            table: "diagnosis_categories",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_categories_ParentId",
            schema: "diagnosis",
            table: "diagnosis_categories",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_metrics_DiagnosisId_SkillId",
            schema: "diagnosis",
            table: "diagnosis_metrics",
            columns: new[] { "DiagnosisId", "SkillId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_metrics_SkillId",
            schema: "diagnosis",
            table: "diagnosis_metrics",
            column: "SkillId");

        migrationBuilder.CreateIndex(
            name: "IX_disability_profiles_NoorCategoryId",
            schema: "diagnosis",
            table: "disability_profiles",
            column: "NoorCategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_items_EvaluationId",
            schema: "diagnosis",
            table: "evaluation_items",
            column: "EvaluationId");

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_items_SectionId",
            schema: "diagnosis",
            table: "evaluation_items",
            column: "SectionId");

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_items_SkillId",
            schema: "diagnosis",
            table: "evaluation_items",
            column: "SkillId");

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_sections_AssigneeId_Status",
            schema: "diagnosis",
            table: "evaluation_sections",
            columns: new[] { "AssigneeId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_sections_EvaluationId",
            schema: "diagnosis",
            table: "evaluation_sections",
            column: "EvaluationId");

        migrationBuilder.CreateIndex(
            name: "IX_evaluations_one_open",
            schema: "diagnosis",
            table: "evaluations",
            column: "StudentId",
            unique: true,
            filter: "\"Status\" IN ('InProgress', 'Submitted')");

        migrationBuilder.CreateIndex(
            name: "IX_evaluations_StudentId_Status",
            schema: "diagnosis",
            table: "evaluations",
            columns: new[] { "StudentId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_noor_categories_Code",
            schema: "diagnosis",
            table: "noor_categories",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnoses_DiagnosisId_Status",
            schema: "diagnosis",
            table: "student_diagnoses",
            columns: new[] { "DiagnosisId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnoses_one_primary",
            schema: "diagnosis",
            table: "student_diagnoses",
            column: "StudentId",
            unique: true,
            filter: "\"IsPrimary\"");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_attachments_StudentDiagnosisId",
            schema: "diagnosis",
            table: "student_diagnosis_attachments",
            column: "StudentDiagnosisId");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_attachments_StudentId",
            schema: "diagnosis",
            table: "student_diagnosis_attachments",
            column: "StudentId");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_history_StudentDiagnosisId",
            schema: "diagnosis",
            table: "student_diagnosis_history",
            column: "StudentDiagnosisId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "assessment_instruments",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "care_team_members",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnosis_metrics",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "disability_profiles",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "evaluation_items",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "seed_markers",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnosis_attachments",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnosis_history",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "noor_categories",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "evaluation_sections",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnoses",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "evaluations",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnoses",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnosis_categories",
            schema: "diagnosis");
    }
}
