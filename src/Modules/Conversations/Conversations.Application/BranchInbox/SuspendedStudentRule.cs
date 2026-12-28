using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>While a suspension of the student stands the guardians do not reach the conversation, and the staff only read it. The student is asked each time: once
/// the suspension is lifted everything is as it was.</summary>
internal sealed class SuspendedStudentRule(IStudentDirectory students) : IWritingRule
{
    public bool StopsEveryChange => true;

    public async Task<Error?> RefusalAsync(Conversation conversation, CancellationToken ct) =>
        (await students.GetAsync([conversation.StudentId], ct)).Single().IsSuspended ? ConversationsErrors.StudentSuspended : null;
}
