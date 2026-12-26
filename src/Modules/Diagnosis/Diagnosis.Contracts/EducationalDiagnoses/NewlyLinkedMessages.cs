using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;

namespace Diagnosis.Contracts.EducationalDiagnoses;

/// <summary>What the Current medical diagnoses that were added after the educational diagnosis started (for a re-diagnosis: after
/// the diagnosis before it started) are linked to in the catalog and the diagnosis does not have. A condition that was on a record
/// before that brings nothing. Nothing is added by itself: a Supervisor picks the disciplines, and adds the items without the
/// permission <c>diagnosis.items.edit</c>. <see cref="Sections"/>: those with an item to add; a signed one takes it once it is
/// returned.</summary>
public sealed record NewlyLinked(
    IReadOnlyList<NewlyLinkedMedicalDiagnosis> MedicalDiagnoses, IReadOnlyList<CatalogName> Disciplines, IReadOnlyList<NewlyLinkedSection> Sections);

public sealed record NewlyLinkedMedicalDiagnosis(Guid Id, CatalogName Diagnosis, DateTimeOffset EnteredAt);

public sealed record NewlyLinkedSection(Guid SectionId, CatalogName Discipline, string State, IReadOnlyList<SectionItemOption> Items);