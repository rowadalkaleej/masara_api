namespace Catalog.Contracts.Checklists;

/// <summary>For the module that fills checklists in: which ones there are, and what their versions hold.</summary>
public interface IChecklistDirectory
{
    /// <summary>The active checklists of the discipline in their current version, by code.</summary>
    /// <param name="checklistId">Only this one, when it is one of them.</param>
    Task<IReadOnlyList<CurrentChecklist>> GetActiveAsync(Guid disciplineId, Guid? checklistId = null, CancellationToken ct = default);

    /// <summary>One version of each of these checklists, the current one or an earlier one: what a diagnosis that started
    /// with it reads, and a re-diagnosis that uses the same. A version that does not exist is absent.</summary>
    /// <param name="numbers">The number of the version by the id of the checklist.</param>
    Task<IReadOnlyList<ChecklistVersionDetails>> GetVersionsAsync(IReadOnlyDictionary<Guid, int> numbers, CancellationToken ct = default);
}

/// <param name="Number">Of the current version.</param>
public sealed record CurrentChecklist(Guid Id, string NameAr, string NameEn, int Number, int ItemCount);
