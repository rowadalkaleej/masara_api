namespace Diagnosis.Contracts.EducationalDiagnoses;

/// <summary>What the catalog is asked with for one student.</summary>
/// <param name="DiagnosisIds">The Current medical diagnoses, each once.</param>
/// <param name="CategoryId">Of the latest approved educational diagnosis.</param>
public sealed record CatalogBasis(IReadOnlyList<Guid> DiagnosisIds, Guid? CategoryId);

/// <summary>What counts for a student when the catalog is asked what it offers them and which specializations they require. It
/// checks no access: that is for the one who asks.</summary>
public interface ICatalogBasisDirectory
{
    /// <summary>One for each of the students; an empty one when nothing counts.</summary>
    Task<IReadOnlyDictionary<Guid, CatalogBasis>> GetAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}
