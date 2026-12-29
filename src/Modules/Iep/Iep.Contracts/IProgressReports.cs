namespace Iep.Contracts;

/// <summary>What another module needs to know of a progress report that it refers to. Whoever asks decides who may see it.</summary>
public interface IProgressReports
{
    /// <summary>Those of the reports that there are, in whatever state. Any version of a report can be asked for, and each answer is about all of them.</summary>
    Task<IReadOnlyList<ProgressReportReference>> GetAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default);

    /// <summary>By the id that was asked for, the guardians who opened the report in any of its versions.</summary>
    Task<ILookup<Guid, Guid>> GetOpenedByAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default);
}

/// <param name="Id">The version that was asked for.</param>
/// <param name="RootId">The first version. It stands for the report: what refers to the report as a whole keeps this id.</param>
/// <param name="NewestId">The newest version that was published; the one that was asked for when there is none.</param>
/// <param name="IsPublished">The guardians of the student read it, in its newest version. Without that nobody but the Supervisors and the care team may learn
/// that it exists, unless it was withdrawn.</param>
/// <param name="IsWithdrawn">The guardians read it before, and do not any more.</param>
/// <param name="FirstDay">The period of the newest version, with <paramref name="LastDay"/>.</param>
public sealed record ProgressReportReference(
    Guid Id, Guid RootId, Guid NewestId, Guid StudentId, bool IsPublished, bool IsWithdrawn, DateOnly FirstDay, DateOnly LastDay);
