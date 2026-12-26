using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.MedicalDiagnoses;

/// <summary>What a student record copies of a medical diagnosis when it is picked: its names, the category the catalog
/// gives it, and the sub-types to choose from.</summary>
public sealed record OfferedMedicalDiagnosis(EntryName Diagnosis, EntryName Category, IReadOnlyList<MedicalSubtype> Subtypes);

public sealed record MedicalSubtype(string Code, string NameAr, string NameEn);

/// <summary>The medical diagnoses and categories a student record can be made with.</summary>
public interface IMedicalDiagnosisDirectory
{
    /// <summary>Those of <paramref name="ids"/> that are active medical diagnoses in an active category. They and their
    /// categories cannot be deleted until the transaction of the calling command ends, so the caller can store their ids.</summary>
    Task<IReadOnlyList<OfferedMedicalDiagnosis>> KeepOfferedAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>The same for the medical categories: those of <paramref name="ids"/> that are active.</summary>
    Task<IReadOnlyList<EntryName>> KeepOfferedCategoriesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}
