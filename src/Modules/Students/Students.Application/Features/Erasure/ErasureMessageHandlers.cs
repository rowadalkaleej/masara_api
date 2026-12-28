using BuildingBlocks.Events;
using BuildingBlocks.Jobs;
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
            m.Id, (ErasureMessageKind)m.Type, m.Contact, m.RequestedOn, m.DueOn, (ErasureRefusalReason?)m.RefusalReason, m.ExtensionReason, m.MedicalKept,
            m.MedicalKeptUntil, m.BackupExpiresOn))];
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

/// <summary>Ends what is unfinished after a day, whatever went wrong with it: nobody knows whether the message arrived, so it counts as failed, and the contact goes.</summary>
internal sealed class UnfinishedErasureMessagesJob(StudentsDbContext db, TimeProvider clock) : IPeriodicJob
{
    private static readonly TimeSpan Patience = TimeSpan.FromDays(1);

    public string Name => "students.unfinished-erasure-messages";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset before = clock.GetUtcNow() - Patience;
        List<ErasureMessage> unfinished = await db.ErasureMessages.Where(m => m.CreatedAt < before).ToListAsync(ct);
        Guid[] ids = [.. unfinished.Select(m => m.RequestId).Distinct()];
        Dictionary<Guid, ErasureRequest> requests = await db.ErasureRequests.Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        foreach (ErasureMessage message in unfinished)
        {
            requests[message.RequestId].Told(message.Type == ErasureMessageType.Extended, sent: false);
            db.ErasureMessages.Remove(message);
        }

        await db.SaveChangesAsync(ct);
    }
}
