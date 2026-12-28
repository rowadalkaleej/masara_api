using Configuration.Contracts.Settings;

namespace Students.Contracts;

/// <summary>How long the data of a student who left is kept, in years (masara_docs, ADR 1).</summary>
public sealed class StudentsSettings : ISettingDefinitionProvider
{
    /// <summary>After the day the student left: everything but the medical records.</summary>
    public const string KeepYears = "students.dataKeeping.years";

    /// <summary>After the day the student left: the medical records, and what says whose they are.</summary>
    public const string KeepMedicalYears = "students.dataKeeping.medicalYears";

    /// <summary>After the last change of the file: an applicant who never enrolled.</summary>
    public const string KeepApplicantYears = "students.dataKeeping.applicantYears";

    public const string MedicalNotShorterRule = "students.dataKeeping.medicalNotShorter";

    private const int MaxYears = 100;

    public IEnumerable<SettingDefinitionSpec> GetDefinitions() =>
    [
        SettingDefinitionSpec.Integer(KeepYears, SettingCategory.StudentManagement, 5, min: 1, max: MaxYears),
        SettingDefinitionSpec.Integer(KeepMedicalYears, SettingCategory.StudentManagement, 10, min: 1, max: MaxYears),
        SettingDefinitionSpec.Integer(KeepApplicantYears, SettingCategory.StudentManagement, 1, min: 1, max: MaxYears),
    ];

    public IEnumerable<SettingRule> GetRules() =>
        [new(MedicalNotShorterRule, [KeepYears, KeepMedicalYears], static v => v[KeepMedicalYears].GetInt32() >= v[KeepYears].GetInt32())];
}
