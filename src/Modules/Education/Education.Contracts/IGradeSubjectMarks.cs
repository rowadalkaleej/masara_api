namespace Education.Contracts;

/// <summary>
/// Tells Education which parts of a grade subject's scale already have marks (review fix, 2026-12-09). The scale is
/// the same every year (students plan S15), so once marks exist its components, their maximum marks and terms, the
/// subject's maximum mark and its own result layout are locked: changing them would change past years' results.
/// Implemented by the module that keeps marks (Students); Education works without one.
/// </summary>
public interface IGradeSubjectMarks
{
    Task<GradeSubjectMarkUsage> GetAsync(Guid gradeSubjectId, CancellationToken ct = default);
}

/// <param name="ComponentIds">The components that have at least one mark.</param>
/// <param name="HasEntries">Whether the grade subject has any mark or mastery level at all.</param>
public sealed record GradeSubjectMarkUsage(IReadOnlySet<Guid> ComponentIds, bool HasEntries)
{
    public static GradeSubjectMarkUsage None { get; } = new(new HashSet<Guid>(), false);
}
