using BuildingBlocks.Erasure;
using BuildingBlocks.Messaging;

namespace Students.Contracts.Erasure;

/// <summary>The two steps of masara_docs, ADR 1.</summary>
[Flags]
public enum ErasureParts
{
    /// <summary>Everything but the medical part, and but what says whose that is. The results stay, anonymous.</summary>
    Rest = 1,

    /// <summary>The diagnoses, the medical support, and the student. Never before <see cref="Rest"/>.</summary>
    Medical = 2,

    All = Rest | Medical,
}

public enum ErasureReason
{
    PeriodEnded,
    Request,
}

/// <summary>Erases a student in every module, for good. It has no endpoint of its own and asks for no permission: whoever sends it has decided that the
/// student may be erased. It refuses only one who is Active or on hold.</summary>
/// <param name="By">Who decided it; null for a job.</param>
public sealed record EraseStudentCommand(Guid StudentId, ErasureParts Parts, ErasureReason Reason, Guid? By) : ICommand<StudentErased>;

/// <param name="Id">Of the record that stays.</param>
/// <param name="Recipients">Kept nowhere: it names people.</param>
public sealed record StudentErased(Guid Id, DateTimeOffset ErasedAt, IReadOnlyList<DataRecipient> Recipients);

public sealed record DataRecipient(RecipientKind Kind, string Name, string? NameEn);

/// <summary>The diagnoses of students, which the Diagnosis module knows. An erasure counts by them who shares what with whom.</summary>
public interface IStudentDiagnoses
{
    /// <summary>A student without a diagnosis that still applies is left out.</summary>
    Task<IReadOnlyDictionary<Guid, StudentDiagnoses>> GetAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}

/// <summary>Entries of the catalog, each once.</summary>
public sealed record StudentDiagnoses(IReadOnlySet<Guid> DiagnosisIds, IReadOnlySet<Guid> CategoryIds);
