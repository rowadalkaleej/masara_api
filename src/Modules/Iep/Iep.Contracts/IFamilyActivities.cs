using Iep.Contracts.Ieps;

namespace Iep.Contracts;

/// <summary>What the family of a student can be asked to do at home, by the student's Active IEP. Whoever asks decides who may see it.</summary>
public interface IFamilyActivities
{
    /// <summary>For each of the students with an Active IEP: what can be sent. A student without one is left out.</summary>
    Task<IReadOnlyList<StudentFamilyActivities>> GetAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);

    /// <summary>Those of the IEPs that are Active now.</summary>
    Task<IReadOnlySet<Guid>> WhichAreActiveAsync(IReadOnlyCollection<Guid> iepIds, CancellationToken ct = default);
}

/// <param name="Activities">None when there is nothing to send.</param>
public sealed record StudentFamilyActivities(Guid StudentId, Guid IepId, IReadOnlyList<FamilyActivity> Activities);

/// <summary>Something to do at home for one objective that is still worked on.</summary>
/// <param name="SourceId">The entry of the family role, or the objective whose suggested family activity it is.</param>
/// <param name="IsSuggested">It is the family activity suggested for the objective, and the family role does not have it.</param>
/// <param name="Objective">What the student learns: the performance of the objective.</param>
public sealed record FamilyActivity(Guid SourceId, bool IsSuggested, Guid ObjectiveId, IepText Objective, IepText Instruction);
