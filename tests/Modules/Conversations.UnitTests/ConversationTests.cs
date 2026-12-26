using Conversations.Domain;
using Conversations.Domain.Core;
using SharedKernel;

namespace Conversations.UnitTests;

public class ConversationTests
{
    private const string Members = "members";

    private static readonly DateTimeOffset Now = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid Student = Guid.CreateVersion7();
    private static readonly Guid Manager = Guid.CreateVersion7();
    private static readonly Guid Person = Guid.CreateVersion7();
    private static readonly Guid Another = Guid.CreateVersion7();

    [Fact]
    public void APerson_IsInItOnce_AndGetsANewRowWhenAddedAgain()
    {
        Conversation conversation = Open();
        Participant first = Added(conversation, Person, ParticipantPermission.Read);

        Assert.Equal((Person, Manager, Now, true), (first.UserId, first.AddedBy, first.AddedAt, !first.CanWrite));
        Assert.Same(first, conversation.FindAdded(Person));
        Assert.Equal(ConversationsErrors.MemberAlreadyAdded, conversation.Add(Member(ParticipantPermission.ReadAndWrite), Person, Manager, Now).Error);
        Assert.Equal(3, conversation.Participants.Count);

        first.Remove(Another, Now.AddDays(1));
        Assert.Null(conversation.FindAdded(Person));
        Participant second = Added(conversation, Person, ParticipantPermission.Read);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal((Another, Now.AddDays(1)), (first.RemovedBy, first.RemovedAt));
        Assert.Equal([0, 1, 2, 3], conversation.Participants.Select(p => (int)p.Position));
        Assert.Same(second, conversation.FindAdded(Person));
    }

    [Fact]
    public void ThoseTakingPart_AreWritersFirst_ThenGroupsBeforePeople_WithoutTheRemovedOnes()
    {
        Conversation conversation = Open();
        Participant reads = Added(conversation, Person, ParticipantPermission.Read);
        Participant writes = Added(conversation, Another, ParticipantPermission.ReadAndWrite);
        Participant removed = Added(conversation, Manager, ParticipantPermission.ReadAndWrite);
        removed.Remove(Manager, Now);

        Assert.Equal([Group(conversation, "writers"), writes, Group(conversation, "readers"), reads], conversation.TakingPart());

        // Without a change of the positions.
        Assert.True(reads.Allow(ParticipantPermission.ReadAndWrite));
        Assert.False(reads.Allow(ParticipantPermission.ReadAndWrite));
        Assert.Equal([Group(conversation, "writers"), reads, writes, Group(conversation, "readers")], conversation.TakingPart());
    }

    [Fact]
    public void Hiding_IsDoneOnce_WithAnEntryThatHoldsTheReason()
    {
        Conversation conversation = Open();

        ConversationAuditEntry entry = conversation.Hide(Manager, "reason", Now).Value!;

        Assert.True(conversation.IsHidden);
        Assert.Equal((ConversationAuditAction.ConversationHidden, conversation.Id, Manager, Now, "reason"),
            (entry.Action, entry.ConversationId, entry.UserId, entry.At, entry.Reason));
        Assert.Null(entry.MessageId);

        Assert.Equal(ConversationsErrors.AlreadyHidden, conversation.Hide(Another, "again", Now.AddDays(1)).Error);
        Assert.Equal(Now, conversation.HiddenAt);
    }

    [Fact]
    public void Moving_KeepsBothStudentsInTheEntry_AndRemovesOnlyThoseWhoAreStillAdded()
    {
        Conversation conversation = Open();
        var other = Guid.CreateVersion7();
        Participant left = Added(conversation, Person, ParticipantPermission.Read);
        left.Remove(Another, Now);
        Participant member = Added(conversation, Another, ParticipantPermission.ReadAndWrite);

        ConversationAuditEntry entry = conversation.MoveTo(other, Manager, "reason", Now.AddDays(1)).Value!;

        Assert.Equal(other, conversation.StudentId);
        Assert.Equal((ConversationAuditAction.ConversationMoved, Student, other, "reason"), (entry.Action, entry.FromStudentId, entry.ToStudentId, entry.Reason));
        Assert.Equal((Manager, Now.AddDays(1)), (member.RemovedBy, member.RemovedAt));
        Assert.Equal((Another, Now), (left.RemovedBy, left.RemovedAt));
        Assert.Equal([Group(conversation, "writers"), Group(conversation, "readers")], conversation.TakingPart());
    }

    [Fact]
    public void AHiddenConversation_DoesNotMove()
    {
        Conversation conversation = Open();
        Participant member = Added(conversation, Person, ParticipantPermission.Read);
        conversation.Hide(Manager, "reason", Now);

        Assert.Equal(ConversationsErrors.AlreadyHidden, conversation.MoveTo(Guid.CreateVersion7(), Manager, "reason", Now).Error);

        Assert.Equal(Student, conversation.StudentId);
        Assert.Null(member.RemovedAt);
    }

    private static Conversation Open() => Conversation.Open(Student, "title",
    [
        new ParticipantRule("readers", ParticipantPermission.Read, ParticipantNotification.InApp, ParticipantModeration.None),
        new ParticipantRule("writers", ParticipantPermission.ReadAndWrite, ParticipantNotification.InApp, ParticipantModeration.None),
    ], Person, Now);

    private static ParticipantRule Member(ParticipantPermission permission) => new(Members, permission, ParticipantNotification.InApp, ParticipantModeration.None);

    private static Participant Added(Conversation conversation, Guid person, ParticipantPermission permission)
    {
        Result<Participant> added = conversation.Add(Member(permission), person, Manager, Now);
        Assert.True(added.IsSuccess);
        return added.Value!;
    }

    private static Participant Group(Conversation conversation, string source) => conversation.Participants.Single(p => p.Source == source);
}
