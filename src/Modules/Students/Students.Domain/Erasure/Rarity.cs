namespace Students.Domain.Erasure;

/// <summary>How far the traits of an anonymous student were made broader. Each step holds the ones before it. Stored as a number.</summary>
internal enum Broadness : short
{
    Exact = 0,
    NoCity = 1,
    AgeRange = 2,
    CategoryOnly = 3,
    StageOnly = 4,
    NoDiagnosisOrGrade = 5,
    NoAge = 6,
}

/// <summary>What could point to one child: a student in one school year. An anonymous one has what its broadness left.</summary>
/// <param name="AgeFrom">In whole years, on the first day of the school year. Null once the age is gone.</param>
internal sealed record StudentTraits(
    Guid AcademicYearId, string? City, int? AgeFrom, int? AgeTo, Guid? GradeId, Guid? StageId,
    IReadOnlySet<Guid> DiagnosisIds, IReadOnlySet<Guid> CategoryIds, Broadness Broadness = Broadness.Exact)
{
    private const int YearsInRange = 3;

    /// <summary>One student in each of their school years, with less in it.</summary>
    public static IReadOnlyList<StudentTraits> Broader(IReadOnlyList<StudentTraits> years, Broadness to)
    {
        // The range is that of the youngest year, moved along. A range of its own for each year would give the age away.
        int first = years.Min(y => y.AgeFrom) ?? 0;
        int below = first % YearsInRange;
        return [.. years.Select(y => y with
        {
            City = to >= Broadness.NoCity ? null : y.City,
            AgeFrom = to >= Broadness.NoAge ? null : to >= Broadness.AgeRange ? y.AgeFrom - below : y.AgeFrom,
            AgeTo = to >= Broadness.NoAge ? null : to >= Broadness.AgeRange ? y.AgeFrom - below + YearsInRange - 1 : y.AgeTo,
            DiagnosisIds = to >= Broadness.CategoryOnly ? new HashSet<Guid>() : y.DiagnosisIds,
            CategoryIds = to >= Broadness.NoDiagnosisOrGrade ? new HashSet<Guid>() : y.CategoryIds,
            GradeId = to >= Broadness.StageOnly ? null : y.GradeId,
            StageId = to >= Broadness.NoDiagnosisOrGrade ? null : y.StageId,
            Broadness = to,
        })];
    }

    /// <summary>Whether <paramref name="other"/> has all that is left of this one. One that was made broader than this one does not say so, and does not count.</summary>
    public bool IsSharedBy(StudentTraits other) =>
        other.AcademicYearId == AcademicYearId
        && other.Broadness <= Broadness
        && (Broadness >= Broadness.NoCity || string.Equals(City?.Trim(), other.City?.Trim(), StringComparison.OrdinalIgnoreCase))
        && (Broadness >= Broadness.NoAge || other.AgeFrom >= AgeFrom && other.AgeTo <= AgeTo)
        && (Broadness >= Broadness.NoDiagnosisOrGrade
            || CategoryIds.SetEquals(other.CategoryIds)
            && (Broadness >= Broadness.CategoryOnly || DiagnosisIds.SetEquals(other.DiagnosisIds))
            && (Broadness >= Broadness.StageOnly ? StageId == other.StageId : GradeId == other.GradeId));
}

/// <summary>No row may point to one child (masara_docs, ADR 1).</summary>
internal static class Rarity
{
    /// <summary>With fewer students of a school year who share the traits, the one that is erased included, they are too rare.</summary>
    public const int FewestAlike = 5;

    /// <summary>The traits as they may stay: broader by as few steps as it takes, and by the same ones in every year.</summary>
    /// <param name="years">The student's, exact.</param>
    /// <param name="others">Every other student of these school years, each once in a year, those who were erased before included.</param>
    public static IReadOnlyList<StudentTraits> Resolve(IReadOnlyList<StudentTraits> years, IReadOnlyCollection<StudentTraits> others)
    {
        foreach (Broadness step in Enum.GetValues<Broadness>())
        {
            IReadOnlyList<StudentTraits> left = StudentTraits.Broader(years, step);
            if (step == Broadness.NoAge || left.All(y => others.Count(y.IsSharedBy) + 1 >= FewestAlike))
            {
                return left;
            }
        }

        throw new InvalidOperationException("The last step always ends it.");
    }

    /// <summary>Whole years on that day.</summary>
    public static int AgeOn(DateOnly dateOfBirth, DateOnly day)
    {
        int age = day.Year - dateOfBirth.Year;
        return dateOfBirth.AddYears(age) > day ? age - 1 : age;
    }
}
