using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The care team members of a conversation as they are returned.</summary>
internal sealed class MemberReads(CareTeamReads careTeam, IStudentDirectory students, PeopleReads people)
{
    /// <summary>Those who were added and not removed, the one added first at the top. Also those without access now, so that they
    /// can be removed: whoever no longer works in the branch has it again once they are back.</summary>
    public async Task<ConversationMember[]> InAsync(Conversation conversation, StudentSummary student, CancellationToken ct)
    {
        Participant[] added = [.. conversation.Participants.Where(p => p.UserId is not null && p.RemovedAt is null).OrderBy(p => p.Position)];
        return await ItemsAsync(added, student, ct);
    }

    public async Task<ConversationMember> OneAsync(Conversation conversation, Participant member, CancellationToken ct) =>
        (await ItemsAsync([member], (await students.GetAsync([conversation.StudentId], ct)).Single(), ct)).Single();

    /// <summary>A line for each time a member was added and removed, the oldest first.</summary>
    public async Task<ConversationLine[]> LinesAsync(Conversation conversation, CancellationToken ct)
    {
        Participant[] added = [.. conversation.Participants.Where(p => p.UserId is not null).OrderBy(p => p.Position)];
        Dictionary<Guid, ConversationPerson> named = await NamesAsync(added, ct);
        return
        [
            .. added.Select(p => new ConversationLine($"{p.Id}-added", "MemberAdded", named[p.UserId!.Value], named[p.AddedBy!.Value], p.AddedAt!.Value))
                .Concat(added.Where(p => p.RemovedAt is not null).Select(p =>
                    new ConversationLine($"{p.Id}-removed", "MemberRemoved", named[p.UserId!.Value], named[p.RemovedBy!.Value], p.RemovedAt!.Value)))
                .OrderBy(l => l.At),
        ];
    }

    private async Task<ConversationMember[]> ItemsAsync(Participant[] members, StudentSummary student, CancellationToken ct)
    {
        if (members.Length == 0)
        {
            return [];
        }

        IReadOnlySet<Guid> onTeam = await careTeam.OfAsync(student, ct);
        Dictionary<Guid, ConversationPerson> named = await NamesAsync(members, ct);
        return
        [
            .. members.Select(p => new ConversationMember(
                named[p.UserId!.Value], p.Permission.ToString(), named[p.AddedBy!.Value], p.AddedAt!.Value, onTeam.Contains(p.UserId.Value))),
        ];
    }

    private async Task<Dictionary<Guid, ConversationPerson>> NamesAsync(Participant[] added, CancellationToken ct) =>
        added.Length == 0 ? [] : await people.GetAsync(added.SelectMany(p => new[] { p.UserId, p.AddedBy, p.RemovedBy }).OfType<Guid>().Distinct(), ct);
}
