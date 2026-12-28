using BuildingBlocks.Events;
using Microsoft.EntityFrameworkCore;
using Students.Contracts.Erasure;
using Students.Domain.Erasure;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <inheritdoc cref="IErasureMessages"/>
internal sealed class WaitingErasureMessages(StudentsDbContext db) : IErasureMessages
{
    public async Task<IReadOnlyList<ErasureMessageContent>> GetManyAsync(IEnumerable<Guid> messageIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. messageIds.Distinct()];
        return [.. (await db.ErasureMessages.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(ct)).Select(m => new ErasureMessageContent(
            m.Id, (ErasureMessageKind)m.Type, m.Contact, m.RequestedOn, m.DueOn, m.RefusalReason?.ToString(), m.ExtensionReason, m.MedicalKept, m.MedicalKeptUntil,
            m.BackupExpiresOn))];
    }
}

/// <summary>Keeps what became of the message, and deletes it with the contact.</summary>
internal sealed class ErasureMessageFinishedHandler(StudentsDbContext db) : IIntegrationEventHandler<ErasureMessageFinished>
{
    public async Task HandleAsync(ErasureMessageFinished e, CancellationToken ct)
    {
        if (await db.ErasureMessages.SingleOrDefaultAsync(m => m.Id == e.MessageId, ct) is not { } message)
        {
            return;
        }

        ErasureRequest request = await db.ErasureRequests.SingleAsync(r => r.Id == message.RequestId, ct);
        request.Told(message.Type == ErasureMessageType.Extended, e.Sent);
        db.ErasureMessages.Remove(message);
    }
}
