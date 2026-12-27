using Iep.Contracts.Ieps;

namespace Iep.Contracts;

/// <summary>What the guardians marked done at home for an IEP. The IEP shows it, and the module that asks the guardians implements this
/// interface, so that the IEP does not depend on it. It answers from its own data, and names people by id.</summary>
public interface IFamilyDoneMarks
{
    /// <summary>The marks that stand on these IEPs, the last one first. One that a guardian took off is not among them.</summary>
    Task<IReadOnlyList<FamilyDoneMark>> GetAsync(IReadOnlyCollection<Guid> iepIds, CancellationToken ct = default);

    /// <summary>The photo of a mark that <see cref="GetAsync"/> gives for this IEP; null when there is none.</summary>
    Task<FamilyPhoto?> OpenPhotoAsync(Guid iepId, Guid doneMarkId, CancellationToken ct = default);
}

/// <param name="Objective">In the words that were sent to the guardians, like <paramref name="Instruction"/>.</param>
/// <param name="PhotoName">Null without a photo.</param>
public sealed record FamilyDoneMark(
    Guid Id, Guid IepId, Guid ObjectiveId, IepText Objective, IepText Instruction, Guid MarkedBy, DateTimeOffset MarkedAt, string? Note, string? PhotoName);

/// <summary>A photo opened for reading. The caller disposes <see cref="Content"/>.</summary>
public sealed record FamilyPhoto(Stream Content, string ContentType, string FileName);
