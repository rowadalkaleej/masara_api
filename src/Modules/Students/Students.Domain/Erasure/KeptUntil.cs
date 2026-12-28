using System.Globalization;
using Students.Domain.Students;

namespace Students.Domain.Erasure;

/// <summary>In years, as they are set (masara_docs, ADR 1).</summary>
internal sealed record KeepingPeriods(int Years, int MedicalYears, int ApplicantYears);

/// <summary>The last day on which the data of a student is kept. Null: it has no end, because the student is at the school or nobody knows from when it
/// counts.</summary>
internal sealed record KeptUntil(DateOnly? Rest, DateOnly? Medical)
{
    /// <summary>The last backup with the data expires so many days after the erasure.</summary>
    public const int BackupDays = 90;

    public static KeptUntil Unknown { get; } = new(null, null);

    /// <param name="hasAttended">See <see cref="Student.HasAttended"/>. One who applied again and stays away has no day that counts.</param>
    /// <param name="leftOn">Null when nobody knows it.</param>
    /// <param name="changedOn">When the file of an applicant who never enrolled was changed last; null when that is not sure.</param>
    public static KeptUntil Of(StudentStatus status, bool hasAttended, DateOnly? leftOn, DateOnly? changedOn, KeepingPeriods periods) => status switch
    {
        StudentStatus.Active or StudentStatus.Suspended => Unknown,
        StudentStatus.Applicant when hasAttended => Unknown,
        StudentStatus.Applicant => new(changedOn?.AddYears(periods.ApplicantYears), changedOn?.AddYears(periods.ApplicantYears)),
        _ => new(leftOn?.AddYears(periods.Years), leftOn?.AddYears(periods.MedicalYears)),
    };

    public bool RestEndedBy(DateOnly today) => Rest < today;

    public bool MedicalEndedBy(DateOnly today) => Medical < today;
}

/// <summary>Who may ask for an erasure.</summary>
internal static class ErasureAge
{
    public const int FirstGrade = 10;

    /// <summary>For a student whose grade does not say its number.</summary>
    public const int WithoutGrade = 15;

    /// <summary>From here on a guardian has to prove that the guardianship continues.</summary>
    public const int Adult = 18;

    /// <param name="gradeCode">Of the last enrolment. The grades that the platform starts with have the codes G1 to G12, and a code never changes.</param>
    public static bool StudentMayAsk(string? gradeCode, int age) => GradeNumber(gradeCode) is { } grade ? grade >= FirstGrade : age >= WithoutGrade;

    private static int? GradeNumber(string? code) =>
        code is ['G', .. string number] && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int grade) && grade is >= 1 and <= 12 ? grade : null;
}
