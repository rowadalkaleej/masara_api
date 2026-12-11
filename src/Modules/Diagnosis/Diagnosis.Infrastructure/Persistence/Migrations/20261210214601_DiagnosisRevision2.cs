using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261210214601_DiagnosisRevision2 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Revision 2 (plans/diagnosis/revision-2.md, Q4): no diagnosis data is kept. Every table of the module is
        // emptied first, so the new required columns and foreign keys apply to empty tables; the starter seed then
        // writes the defaults again (its markers are emptied too).
        migrationBuilder.Sql("""
            DO $$
            DECLARE r record;
            BEGIN
                FOR r IN SELECT tablename FROM pg_tables WHERE schemaname = 'diagnosis' AND tablename <> '__EFMigrationsHistory' LOOP
                    EXECUTE format('TRUNCATE TABLE diagnosis.%I CASCADE', r.tablename);
                END LOOP;
            END $$;
            """);

        migrationBuilder.DropIndex(
            name: "IX_care_team_members_StudentId_AcademicYearId_UserId_Disciplin~",
            schema: "diagnosis",
            table: "care_team_members");

        migrationBuilder.DropColumn(
            name: "PartOfIds",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropColumn(
            name: "Severities",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropColumn(
            name: "SubtypeIds",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropColumn(
            name: "Tests",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropColumn(
            name: "Values",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropColumn(
            name: "Discipline",
            schema: "diagnosis",
            table: "evaluation_sections");

        migrationBuilder.DropColumn(
            name: "Levels",
            schema: "diagnosis",
            table: "evaluation_items");

        migrationBuilder.DropColumn(
            name: "Parent",
            schema: "diagnosis",
            table: "evaluation_items");

        migrationBuilder.DropColumn(
            name: "ScaleRevision",
            schema: "diagnosis",
            table: "evaluation_items");

        migrationBuilder.DropColumn(
            name: "SourceDiagnosisIds",
            schema: "diagnosis",
            table: "evaluation_items");

        migrationBuilder.DropColumn(
            name: "Staff",
            schema: "diagnosis",
            table: "evaluation_items");

        migrationBuilder.DropColumn(
            name: "Discipline",
            schema: "diagnosis",
            table: "diagnosis_metrics");

        migrationBuilder.DropColumn(
            name: "ScaleId",
            schema: "diagnosis",
            table: "diagnosis_metrics");

        migrationBuilder.DropColumn(
            name: "Codes",
            schema: "diagnosis",
            table: "diagnoses");

        migrationBuilder.DropColumn(
            name: "Fields",
            schema: "diagnosis",
            table: "diagnoses");

        migrationBuilder.DropColumn(
            name: "Scales",
            schema: "diagnosis",
            table: "diagnoses");

        migrationBuilder.DropColumn(
            name: "Subtypes",
            schema: "diagnosis",
            table: "diagnoses");

        migrationBuilder.DropColumn(
            name: "Discipline",
            schema: "diagnosis",
            table: "care_team_members");

        migrationBuilder.RenameColumn(
            name: "Type",
            schema: "diagnosis",
            table: "evaluations",
            newName: "Purpose");

        migrationBuilder.RenameColumn(
            name: "ScaleId",
            schema: "diagnosis",
            table: "evaluation_items",
            newName: "DomainId");

        migrationBuilder.RenameColumn(
            name: "ScaleCode",
            schema: "diagnosis",
            table: "evaluation_items",
            newName: "Unit");

        migrationBuilder.AddColumn<Guid>(
            name: "TypeId",
            schema: "diagnosis",
            table: "evaluations",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<int>(
            name: "WeakBelow",
            schema: "diagnosis",
            table: "evaluations",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "DisciplineId",
            schema: "diagnosis",
            table: "evaluation_sections",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "DisciplineId",
            schema: "diagnosis",
            table: "diagnosis_metrics",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<string>(
            name: "Unit",
            schema: "diagnosis",
            table: "diagnosis_metrics",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "DisciplineId",
            schema: "diagnosis",
            table: "care_team_members",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.CreateTable(
            name: "diagnosis_codes",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                System = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SystemOther = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                LabelAr = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                LabelEn = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_codes", x => x.Id);
                table.ForeignKey(
                    name: "FK_diagnosis_codes_diagnoses_DiagnosisId",
                    column: x => x.DiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "diagnosis_report_fields",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Unit = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                Min = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                Max = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                PerSide = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                Required = table.Column<bool>(type: "boolean", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_report_fields", x => x.Id);
                table.ForeignKey(
                    name: "FK_diagnosis_report_fields_diagnoses_DiagnosisId",
                    column: x => x.DiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "diagnosis_severity_scales",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                MinValue = table.Column<int>(type: "integer", nullable: false),
                MaxValue = table.Column<int>(type: "integer", nullable: false),
                PerSide = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                Required = table.Column<bool>(type: "boolean", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_severity_scales", x => x.Id);
                table.CheckConstraint("CK_diagnosis_severity_scales_range", "\"MinValue\" <= \"MaxValue\"");
                table.ForeignKey(
                    name: "FK_diagnosis_severity_scales_diagnoses_DiagnosisId",
                    column: x => x.DiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "diagnosis_subtypes",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Group = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                Multiple = table.Column<bool>(type: "boolean", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_subtypes", x => x.Id);
                table.ForeignKey(
                    name: "FK_diagnosis_subtypes_diagnoses_DiagnosisId",
                    column: x => x.DiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "disciplines",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NeedsSubject = table.Column<bool>(type: "boolean", nullable: false),
                SpecializationId = table.Column<Guid>(type: "uuid", nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_disciplines", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_item_answers",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Respondent = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Score = table.Column<int>(type: "integer", nullable: true),
                Number = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                AnsweredBy = table.Column<Guid>(type: "uuid", nullable: true),
                AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_evaluation_item_answers", x => x.Id);
                table.CheckConstraint("CK_evaluation_item_answers_score", "\"Score\" IS NULL OR \"Score\" BETWEEN 0 AND 10");
                table.ForeignKey(
                    name: "FK_evaluation_item_answers_evaluation_items_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "diagnosis",
                    principalTable: "evaluation_items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_item_sources",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_evaluation_item_sources", x => x.Id);
                table.ForeignKey(
                    name: "FK_evaluation_item_sources_diagnoses_DiagnosisId",
                    column: x => x.DiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_evaluation_item_sources_evaluation_items_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "diagnosis",
                    principalTable: "evaluation_items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_rating_levels",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EvaluationId = table.Column<Guid>(type: "uuid", nullable: false),
                Value = table.Column<int>(type: "integer", nullable: false),
                MeaningAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                MeaningEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_evaluation_rating_levels", x => x.Id);
                table.ForeignKey(
                    name: "FK_evaluation_rating_levels_evaluations_EvaluationId",
                    column: x => x.EvaluationId,
                    principalSchema: "diagnosis",
                    principalTable: "evaluations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_types",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Purpose = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_evaluation_types", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "rating_levels",
            schema: "diagnosis",
            columns: table => new
            {
                Value = table.Column<int>(type: "integer", nullable: false),
                MeaningAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                MeaningEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_rating_levels", x => x.Value);
                table.CheckConstraint("CK_rating_levels_value", "\"Value\" BETWEEN 0 AND 10");
            });

        migrationBuilder.CreateTable(
            name: "rating_settings",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                WeakBelow = table.Column<int>(type: "integer", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_rating_settings", x => x.Id);
                table.CheckConstraint("CK_rating_settings_weak_below", "\"WeakBelow\" BETWEEN 1 AND 10");
            });

        migrationBuilder.CreateTable(
            name: "student_diagnosis_parts",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompositeId = table.Column<Guid>(type: "uuid", nullable: false),
                PartId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnosis_parts", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnosis_parts_student_diagnoses_CompositeId",
                    column: x => x.CompositeId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_student_diagnosis_parts_student_diagnoses_PartId",
                    column: x => x.PartId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "student_diagnosis_tests",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                Instrument = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                InstrumentId = table.Column<Guid>(type: "uuid", nullable: true),
                Date = table.Column<DateOnly>(type: "date", nullable: true),
                Assessor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Result = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnosis_tests", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnosis_tests_assessment_instruments_InstrumentId",
                    column: x => x.InstrumentId,
                    principalSchema: "diagnosis",
                    principalTable: "assessment_instruments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_student_diagnosis_tests_student_diagnoses_StudentDiagnosisId",
                    column: x => x.StudentDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "diagnosis_report_field_options",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                FieldId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_report_field_options", x => x.Id);
                table.ForeignKey(
                    name: "FK_diagnosis_report_field_options_diagnosis_report_fields_Fiel~",
                    column: x => x.FieldId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_report_fields",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "student_diagnosis_field_values",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                FieldId = table.Column<Guid>(type: "uuid", nullable: false),
                Side = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                Number = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Date = table.Column<DateOnly>(type: "date", nullable: true),
                Bool = table.Column<bool>(type: "boolean", nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnosis_field_values", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnosis_field_values_diagnosis_report_fields_Fiel~",
                    column: x => x.FieldId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_report_fields",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_student_diagnosis_field_values_student_diagnoses_StudentDia~",
                    column: x => x.StudentDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "diagnosis_severity_levels",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                ScaleId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                From = table.Column<int>(type: "integer", nullable: false),
                To = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_severity_levels", x => x.Id);
                table.CheckConstraint("CK_diagnosis_severity_levels_band", "\"From\" <= \"To\"");
                table.ForeignKey(
                    name: "FK_diagnosis_severity_levels_diagnosis_severity_scales_ScaleId",
                    column: x => x.ScaleId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_severity_scales",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "student_diagnosis_severities",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                ScaleId = table.Column<Guid>(type: "uuid", nullable: false),
                Value = table.Column<int>(type: "integer", nullable: false),
                Side = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnosis_severities", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnosis_severities_diagnosis_severity_scales_Scal~",
                    column: x => x.ScaleId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_severity_scales",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_student_diagnosis_severities_student_diagnoses_StudentDiagn~",
                    column: x => x.StudentDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "student_diagnosis_subtypes",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                SubtypeId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnosis_subtypes", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnosis_subtypes_diagnosis_subtypes_SubtypeId",
                    column: x => x.SubtypeId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_subtypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_student_diagnosis_subtypes_student_diagnoses_StudentDiagnos~",
                    column: x => x.StudentDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "domain_disciplines",
            schema: "diagnosis",
            columns: table => new
            {
                DomainId = table.Column<Guid>(type: "uuid", nullable: false),
                DisciplineId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_domain_disciplines", x => x.DomainId);
                table.ForeignKey(
                    name: "FK_domain_disciplines_disciplines_DisciplineId",
                    column: x => x.DisciplineId,
                    principalSchema: "diagnosis",
                    principalTable: "disciplines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "student_diagnosis_field_value_options",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FieldValueId = table.Column<Guid>(type: "uuid", nullable: false),
                OptionId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_diagnosis_field_value_options", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_diagnosis_field_value_options_diagnosis_report_fiel~",
                    column: x => x.OptionId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_report_field_options",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_student_diagnosis_field_value_options_student_diagnosis_fie~",
                    column: x => x.FieldValueId,
                    principalSchema: "diagnosis",
                    principalTable: "student_diagnosis_field_values",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnoses_CausedById",
            schema: "diagnosis",
            table: "student_diagnoses",
            column: "CausedById");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnoses_ReplacesId",
            schema: "diagnosis",
            table: "student_diagnoses",
            column: "ReplacesId");

        migrationBuilder.CreateIndex(
            name: "IX_evaluations_TypeId",
            schema: "diagnosis",
            table: "evaluations",
            column: "TypeId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_evaluations_weak_below",
            schema: "diagnosis",
            table: "evaluations",
            sql: "\"WeakBelow\" BETWEEN 1 AND 10");

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_sections_DisciplineId",
            schema: "diagnosis",
            table: "evaluation_sections",
            column: "DisciplineId");

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_metrics_DisciplineId",
            schema: "diagnosis",
            table: "diagnosis_metrics",
            column: "DisciplineId");

        migrationBuilder.CreateIndex(
            name: "IX_care_team_members_DisciplineId",
            schema: "diagnosis",
            table: "care_team_members",
            column: "DisciplineId");

        migrationBuilder.CreateIndex(
            name: "IX_care_team_members_StudentId_AcademicYearId_UserId_Disciplin~",
            schema: "diagnosis",
            table: "care_team_members",
            columns: new[] { "StudentId", "AcademicYearId", "UserId", "DisciplineId", "SubjectId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_codes_DiagnosisId_System_Code",
            schema: "diagnosis",
            table: "diagnosis_codes",
            columns: new[] { "DiagnosisId", "System", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_report_field_options_FieldId_Code",
            schema: "diagnosis",
            table: "diagnosis_report_field_options",
            columns: new[] { "FieldId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_report_fields_DiagnosisId_Code",
            schema: "diagnosis",
            table: "diagnosis_report_fields",
            columns: new[] { "DiagnosisId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_severity_levels_ScaleId_Code",
            schema: "diagnosis",
            table: "diagnosis_severity_levels",
            columns: new[] { "ScaleId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_severity_scales_DiagnosisId_Code",
            schema: "diagnosis",
            table: "diagnosis_severity_scales",
            columns: new[] { "DiagnosisId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_subtypes_DiagnosisId_Code",
            schema: "diagnosis",
            table: "diagnosis_subtypes",
            columns: new[] { "DiagnosisId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_disciplines_Code",
            schema: "diagnosis",
            table: "disciplines",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_domain_disciplines_DisciplineId",
            schema: "diagnosis",
            table: "domain_disciplines",
            column: "DisciplineId");

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_item_answers_ItemId_Respondent",
            schema: "diagnosis",
            table: "evaluation_item_answers",
            columns: new[] { "ItemId", "Respondent" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_item_sources_DiagnosisId",
            schema: "diagnosis",
            table: "evaluation_item_sources",
            column: "DiagnosisId");

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_item_sources_ItemId_DiagnosisId",
            schema: "diagnosis",
            table: "evaluation_item_sources",
            columns: new[] { "ItemId", "DiagnosisId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_rating_levels_EvaluationId_Value",
            schema: "diagnosis",
            table: "evaluation_rating_levels",
            columns: new[] { "EvaluationId", "Value" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_types_Code",
            schema: "diagnosis",
            table: "evaluation_types",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_evaluation_types_one_active_purpose",
            schema: "diagnosis",
            table: "evaluation_types",
            column: "Purpose",
            unique: true,
            filter: "\"IsActive\" AND \"Purpose\" IN ('Initial', 'Review')");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_field_value_options_FieldValueId_OptionId",
            schema: "diagnosis",
            table: "student_diagnosis_field_value_options",
            columns: new[] { "FieldValueId", "OptionId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_field_value_options_OptionId",
            schema: "diagnosis",
            table: "student_diagnosis_field_value_options",
            column: "OptionId");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_field_values_FieldId",
            schema: "diagnosis",
            table: "student_diagnosis_field_values",
            column: "FieldId");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_field_values_StudentDiagnosisId_FieldId_S~",
            schema: "diagnosis",
            table: "student_diagnosis_field_values",
            columns: new[] { "StudentDiagnosisId", "FieldId", "Side" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_parts_CompositeId_PartId",
            schema: "diagnosis",
            table: "student_diagnosis_parts",
            columns: new[] { "CompositeId", "PartId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_parts_PartId",
            schema: "diagnosis",
            table: "student_diagnosis_parts",
            column: "PartId");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_severities_ScaleId",
            schema: "diagnosis",
            table: "student_diagnosis_severities",
            column: "ScaleId");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_severities_StudentDiagnosisId_ScaleId_Side",
            schema: "diagnosis",
            table: "student_diagnosis_severities",
            columns: new[] { "StudentDiagnosisId", "ScaleId", "Side" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_subtypes_StudentDiagnosisId_SubtypeId",
            schema: "diagnosis",
            table: "student_diagnosis_subtypes",
            columns: new[] { "StudentDiagnosisId", "SubtypeId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_subtypes_SubtypeId",
            schema: "diagnosis",
            table: "student_diagnosis_subtypes",
            column: "SubtypeId");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_tests_InstrumentId",
            schema: "diagnosis",
            table: "student_diagnosis_tests",
            column: "InstrumentId");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnosis_tests_StudentDiagnosisId",
            schema: "diagnosis",
            table: "student_diagnosis_tests",
            column: "StudentDiagnosisId");

        migrationBuilder.AddForeignKey(
            name: "FK_care_team_members_disciplines_DisciplineId",
            schema: "diagnosis",
            table: "care_team_members",
            column: "DisciplineId",
            principalSchema: "diagnosis",
            principalTable: "disciplines",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_diagnosis_metrics_disciplines_DisciplineId",
            schema: "diagnosis",
            table: "diagnosis_metrics",
            column: "DisciplineId",
            principalSchema: "diagnosis",
            principalTable: "disciplines",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_evaluation_sections_disciplines_DisciplineId",
            schema: "diagnosis",
            table: "evaluation_sections",
            column: "DisciplineId",
            principalSchema: "diagnosis",
            principalTable: "disciplines",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_evaluations_evaluation_types_TypeId",
            schema: "diagnosis",
            table: "evaluations",
            column: "TypeId",
            principalSchema: "diagnosis",
            principalTable: "evaluation_types",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_student_diagnoses_student_diagnoses_CausedById",
            schema: "diagnosis",
            table: "student_diagnoses",
            column: "CausedById",
            principalSchema: "diagnosis",
            principalTable: "student_diagnoses",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);

        migrationBuilder.AddForeignKey(
            name: "FK_student_diagnoses_student_diagnoses_ReplacesId",
            schema: "diagnosis",
            table: "student_diagnoses",
            column: "ReplacesId",
            principalSchema: "diagnosis",
            principalTable: "student_diagnoses",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_care_team_members_disciplines_DisciplineId",
            schema: "diagnosis",
            table: "care_team_members");

        migrationBuilder.DropForeignKey(
            name: "FK_diagnosis_metrics_disciplines_DisciplineId",
            schema: "diagnosis",
            table: "diagnosis_metrics");

        migrationBuilder.DropForeignKey(
            name: "FK_evaluation_sections_disciplines_DisciplineId",
            schema: "diagnosis",
            table: "evaluation_sections");

        migrationBuilder.DropForeignKey(
            name: "FK_evaluations_evaluation_types_TypeId",
            schema: "diagnosis",
            table: "evaluations");

        migrationBuilder.DropForeignKey(
            name: "FK_student_diagnoses_student_diagnoses_CausedById",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropForeignKey(
            name: "FK_student_diagnoses_student_diagnoses_ReplacesId",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropTable(
            name: "diagnosis_codes",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnosis_severity_levels",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "domain_disciplines",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "evaluation_item_answers",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "evaluation_item_sources",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "evaluation_rating_levels",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "evaluation_types",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "rating_levels",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "rating_settings",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnosis_field_value_options",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnosis_parts",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnosis_severities",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnosis_subtypes",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnosis_tests",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "disciplines",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnosis_report_field_options",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_diagnosis_field_values",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnosis_severity_scales",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnosis_subtypes",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnosis_report_fields",
            schema: "diagnosis");

        migrationBuilder.DropIndex(
            name: "IX_student_diagnoses_CausedById",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropIndex(
            name: "IX_student_diagnoses_ReplacesId",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropIndex(
            name: "IX_evaluations_TypeId",
            schema: "diagnosis",
            table: "evaluations");

        migrationBuilder.DropCheckConstraint(
            name: "CK_evaluations_weak_below",
            schema: "diagnosis",
            table: "evaluations");

        migrationBuilder.DropIndex(
            name: "IX_evaluation_sections_DisciplineId",
            schema: "diagnosis",
            table: "evaluation_sections");

        migrationBuilder.DropIndex(
            name: "IX_diagnosis_metrics_DisciplineId",
            schema: "diagnosis",
            table: "diagnosis_metrics");

        migrationBuilder.DropIndex(
            name: "IX_care_team_members_DisciplineId",
            schema: "diagnosis",
            table: "care_team_members");

        migrationBuilder.DropIndex(
            name: "IX_care_team_members_StudentId_AcademicYearId_UserId_Disciplin~",
            schema: "diagnosis",
            table: "care_team_members");

        migrationBuilder.DropColumn(
            name: "TypeId",
            schema: "diagnosis",
            table: "evaluations");

        migrationBuilder.DropColumn(
            name: "WeakBelow",
            schema: "diagnosis",
            table: "evaluations");

        migrationBuilder.DropColumn(
            name: "DisciplineId",
            schema: "diagnosis",
            table: "evaluation_sections");

        migrationBuilder.DropColumn(
            name: "DisciplineId",
            schema: "diagnosis",
            table: "diagnosis_metrics");

        migrationBuilder.DropColumn(
            name: "Unit",
            schema: "diagnosis",
            table: "diagnosis_metrics");

        migrationBuilder.DropColumn(
            name: "DisciplineId",
            schema: "diagnosis",
            table: "care_team_members");

        migrationBuilder.RenameColumn(
            name: "Purpose",
            schema: "diagnosis",
            table: "evaluations",
            newName: "Type");

        migrationBuilder.RenameColumn(
            name: "Unit",
            schema: "diagnosis",
            table: "evaluation_items",
            newName: "ScaleCode");

        migrationBuilder.RenameColumn(
            name: "DomainId",
            schema: "diagnosis",
            table: "evaluation_items",
            newName: "ScaleId");

        migrationBuilder.AddColumn<string>(
            name: "PartOfIds",
            schema: "diagnosis",
            table: "student_diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Severities",
            schema: "diagnosis",
            table: "student_diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "SubtypeIds",
            schema: "diagnosis",
            table: "student_diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Tests",
            schema: "diagnosis",
            table: "student_diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Values",
            schema: "diagnosis",
            table: "student_diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Discipline",
            schema: "diagnosis",
            table: "evaluation_sections",
            type: "character varying(30)",
            maxLength: 30,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Levels",
            schema: "diagnosis",
            table: "evaluation_items",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Parent",
            schema: "diagnosis",
            table: "evaluation_items",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ScaleRevision",
            schema: "diagnosis",
            table: "evaluation_items",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SourceDiagnosisIds",
            schema: "diagnosis",
            table: "evaluation_items",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Staff",
            schema: "diagnosis",
            table: "evaluation_items",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Discipline",
            schema: "diagnosis",
            table: "diagnosis_metrics",
            type: "character varying(30)",
            maxLength: 30,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<Guid>(
            name: "ScaleId",
            schema: "diagnosis",
            table: "diagnosis_metrics",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Codes",
            schema: "diagnosis",
            table: "diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Fields",
            schema: "diagnosis",
            table: "diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Scales",
            schema: "diagnosis",
            table: "diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Subtypes",
            schema: "diagnosis",
            table: "diagnoses",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Discipline",
            schema: "diagnosis",
            table: "care_team_members",
            type: "character varying(30)",
            maxLength: 30,
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateIndex(
            name: "IX_care_team_members_StudentId_AcademicYearId_UserId_Disciplin~",
            schema: "diagnosis",
            table: "care_team_members",
            columns: new[] { "StudentId", "AcademicYearId", "UserId", "Discipline", "SubjectId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);
    }
}
