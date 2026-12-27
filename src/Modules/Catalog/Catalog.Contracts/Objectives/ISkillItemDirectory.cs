namespace Catalog.Contracts.Objectives;

/// <summary>What hangs on skill items, active or not, for the module that turns them into goals and objectives. An id that is
/// no skill item is absent.</summary>
public interface ISkillItemDirectory
{
    /// <summary>What <see cref="ListSkillItemObjectivesQuery"/> gives, for each of the skill items: an empty list when none is
    /// linked.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<SkillItemObjective>>> GetObjectivesAsync(
        IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, SkillItemPlace>> GetPlacesAsync(IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct = default);
}

/// <param name="Domain">The domain of the skill area of the item.</param>
/// <param name="SkillAreaSubjectIds">The Education subjects that the active goals of the skill area name, each once. Only goals
/// of the Academic domain name one.</param>
public sealed record SkillItemPlace(EntryName Domain, IReadOnlyList<Guid> SkillAreaSubjectIds);
