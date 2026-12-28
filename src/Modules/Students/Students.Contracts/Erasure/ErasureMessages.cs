using BuildingBlocks.Events;

namespace Students.Contracts.Erasure;

/// <summary>A message waits for the person who asked for an erasure. It names neither the student nor the contact, because an event is kept.</summary>
public sealed record ErasureMessageReady(Guid EventId, DateTimeOffset OccurredAtUtc, Guid MessageId) : IIntegrationEvent;

/// <summary>Raised by whoever sent it: the message left or finally failed, so the contact is not needed any more.</summary>
public sealed record ErasureMessageFinished(Guid EventId, DateTimeOffset OccurredAtUtc, Guid MessageId, bool Sent) : IIntegrationEvent;

public enum ErasureMessageKind
{
    Extended = 1,
    Refused = 2,
    Approved = 3,
}

/// <summary>The reasons of <see cref="RefuseErasureRequestCommand"/>.</summary>
public enum ErasureRefusalReason
{
    StillEnrolled = 1,
    LawSetsPeriod = 2,
    CourtCase = 3,
    RepeatedWithoutCause = 4,
    UnusualEffort = 5,
}

/// <param name="Contact">A phone number (E.164) or an e-mail address, of somebody who may have no account.</param>
/// <param name="ExtensionReason">In the words of who extended it.</param>
/// <param name="MedicalKept">Whether the medical records stay; <paramref name="MedicalKeptUntil"/> is null when that day is not known.</param>
/// <param name="BackupExpiresOn">The day on which the last backup with the data expires; only after an approval.</param>
public sealed record ErasureMessageContent(
    Guid Id, ErasureMessageKind Kind, string Contact, DateOnly RequestedOn, DateOnly? DueOn, ErasureRefusalReason? RefusalReason,
    string? ExtensionReason, bool MedicalKept, DateOnly? MedicalKeptUntil, DateOnly? BackupExpiresOn);

public interface IErasureMessages
{
    /// <summary>Those that still wait. One that was finished is left out.</summary>
    Task<IReadOnlyList<ErasureMessageContent>> GetManyAsync(IEnumerable<Guid> messageIds, CancellationToken ct = default);
}
