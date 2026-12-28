namespace Iep.Contracts;

/// <summary>What another module needs to know of a progress report that it refers to. Whoever asks decides who may see it.</summary>
public interface IProgressReports
{
    /// <summary>Those of the reports that there are, in whatever state.</summary>
    Task<IReadOnlyList<ProgressReportReference>> GetAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default);
}

/// <param name="IsPublished">The guardians of the student read it. Without that nobody but the Supervisors and the care team may learn that it exists.</param>
public sealed record ProgressReportReference(Guid Id, Guid StudentId, bool IsPublished, DateOnly FirstDay, DateOnly LastDay);
