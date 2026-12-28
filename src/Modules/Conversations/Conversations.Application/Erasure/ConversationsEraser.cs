using BuildingBlocks.Erasure;
using BuildingBlocks.Persistence;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Erasure;

/// <summary>The conversations that are about the student now, with all that is in them. One that was moved to another student stays there.</summary>
internal sealed class ConversationsEraser(ConversationsDbContext db) : IStudentEraser
{
    public async Task EraseAsync(StudentErasure erasure, CancellationToken ct)
    {
        await AmbientTransactions.EnlistAsync(db, ct);
        Guid student = erasure.StudentId;
        IQueryable<Guid> conversations = db.Conversations.Where(c => c.StudentId == student).Select(c => c.Id);
        IQueryable<Guid> messages = db.Messages.Where(m => conversations.Contains(m.ConversationId)).Select(m => m.Id);
        IQueryable<Guid> activities = db.Set<RequestedActivity>().Where(a => conversations.Contains(a.ConversationId)).Select(a => a.Id);

        erasure.Removed(await conversations.ToListAsync(ct));
        erasure.Removed(await messages.ToListAsync(ct));
        erasure.Removed(await activities.ToListAsync(ct));
        erasure.Removed(await db.ReportRequestLinks.Where(l => conversations.Contains(l.ConversationId)).Select(l => l.Id).ToListAsync(ct));
        erasure.RemovedFiles(await db.Set<Attachment>().Where(a => messages.Contains(a.MessageId)).Select(a => a.StorageKey).ToListAsync(ct));
        erasure.RemovedFiles(await db.Set<DoneMark>().Where(d => activities.Contains(d.ActivityId)).Select(d => d.PhotoStorageKey).ToListAsync(ct));

        await db.AuditEntries.Where(e => conversations.Contains(e.ConversationId)).ExecuteDeleteAsync(ct);
        await db.AuditEntries.Where(e => e.FromStudentId == student).ExecuteUpdateAsync(e => e.SetProperty(x => x.FromStudentId, (Guid?)null), ct);
        await db.AuditEntries.Where(e => e.ToStudentId == student).ExecuteUpdateAsync(e => e.SetProperty(x => x.ToStudentId, (Guid?)null), ct);
        await db.ReadMarks.Where(r => conversations.Contains(r.ConversationId)).ExecuteDeleteAsync(ct);
        // Before the participants, whom they name. Their files and who read them go with them, as the rest does with the conversation.
        await db.Messages.Where(m => conversations.Contains(m.ConversationId)).ExecuteDeleteAsync(ct);
        await db.Conversations.Where(c => c.StudentId == student).ExecuteDeleteAsync(ct);

        Guid[] guardians = [.. erasure.Guardians.Select(g => g.UserId)];
        await db.LastSeen.Where(l => guardians.Contains(l.UserId)).ExecuteDeleteAsync(ct);
    }
}
