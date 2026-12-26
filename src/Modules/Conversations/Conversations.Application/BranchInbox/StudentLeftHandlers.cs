using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;
using Students.Contracts.Enrolments;

namespace Conversations.Application.BranchInbox;

/// <summary>Closes the conversations of a student who has left the school. By the status the student has now, whatever was
/// told and when: one who is back keeps them open, and closing twice changes nothing. The handler saves.</summary>
internal sealed class StudentLeftWrites(ConversationsDbContext db, IStudentDirectory students, BranchInboxWrites inbox)
{
    public async Task CloseIfLeftAsync(Guid studentId, CancellationToken ct)
    {
        if ((await students.GetAsync([studentId], ct)).SingleOrDefault() is not { IsApplicantOrEnrolled: false })
        {
            return;
        }

        // In one order, so that two at the same time do not wait for each other.
        List<Conversation> open = await db.Conversations.Include(c => c.Participants)
            .Where(c => c.StudentId == studentId && c.HiddenAt == null
                && db.InboxEntries.Any(e => e.ConversationId == c.Id && e.Status != ConversationStatus.Closed))
            .OrderBy(c => c.Id).ToListAsync(ct);
        foreach (Conversation conversation in open)
        {
            await inbox.ChangeAsync(conversation, entry =>
            {
                // It may have been moved to another student meanwhile.
                if (conversation.StudentId == studentId)
                {
                    entry.Close();
                }
            }, ct);
        }
    }
}

/// <summary>When the status is set on the student's file.</summary>
internal sealed class StudentStatusChangedHandler(StudentLeftWrites writes) : IIntegrationEventHandler<StudentFileChanged>
{
    public Task HandleAsync(StudentFileChanged e, CancellationToken ct) => e.What == "status" ? writes.CloseIfLeftAsync(e.StudentId, ct) : Task.CompletedTask;
}

/// <summary>When the enrolment is withdrawn, which changes the status without the other event.</summary>
internal sealed class StudentWithdrawnHandler(StudentLeftWrites writes) : IIntegrationEventHandler<StudentWithdrawn>
{
    public Task HandleAsync(StudentWithdrawn e, CancellationToken ct) => writes.CloseIfLeftAsync(e.StudentId, ct);
}

/// <summary>The same, asked by the job (see <see cref="BranchInboxJob"/>).</summary>
internal sealed record CloseForStudentWhoLeftCommand(Guid StudentId) : ICommand;

internal sealed class CloseForStudentWhoLeftHandler(ConversationsDbContext db, StudentLeftWrites writes) : ICommandHandler<CloseForStudentWhoLeftCommand>
{
    public async Task<Result> HandleAsync(CloseForStudentWhoLeftCommand command, CancellationToken ct = default)
    {
        await writes.CloseIfLeftAsync(command.StudentId, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
