namespace Catalog.Contracts.Checklists;

/// <summary>For the module that fills checklists in: which ones there are. What a version holds is read with
/// <see cref="GetChecklistVersionQuery"/>.</summary>
public interface IChecklistDirectory
{
    /// <summary>The active checklists of the discipline in their current version, by code.</summary>
    Task<IReadOnlyList<CurrentChecklist>> GetActiveAsync(Guid disciplineId, CancellationToken ct = default);
}

/// <param name="Number">Of the current version.</param>
public sealed record CurrentChecklist(Guid Id, string NameAr, string NameEn, int Number, int ItemCount);
