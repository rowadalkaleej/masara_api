using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;

namespace Conversations.UnitTests;

/// <summary>Whose answer a conversation waits for, since when, and what ends the waiting.</summary>
public class InboxEntryTests
{
    private static readonly DateTimeOffset Opened = new(2027, 1, 10, 8, 0, 0, TimeSpan.Zero);

    private readonly Conversation conversation = Conversation.Open(Guid.CreateVersion7(), "title", InboxParticipants.Rules, Guid.CreateVersion7(), Opened);
    private readonly InboxEntry entry;

    public InboxEntryTests() => entry = InboxEntry.Create(conversation, ConversationKind.Question, By(ParticipantSources.Guardians));

    [Fact]
    public void AQuestion_WaitsForASupervisorSinceItWasOpened() => AssertIs(ConversationStatus.WaitingForSupervisor, Opened, told: false);

    [Fact]
    public void AGuardiansSecondMessage_KeepsWaitingSince_AndTheReminderMark()
    {
        Assert.True(entry.TryMarkOverdueTold(Opened));

        entry.MessageWritten(By(ParticipantSources.Guardians), Opened.AddDays(3));

        AssertIs(ConversationStatus.WaitingForSupervisor, Opened, told: true);
    }

    [Fact]
    public void ASupervisorsAnswer_StartsTheWaitForAGuardian_AndClearsTheMark()
    {
        Assert.True(entry.TryMarkOverdueTold(Opened));

        entry.MessageWritten(By(ParticipantSources.Supervisors), Opened.AddDays(3));
        AssertIs(ConversationStatus.WaitingForGuardian, Opened.AddDays(3), told: false);

        // What they add starts it again.
        entry.MessageWritten(By(ParticipantSources.Supervisors), Opened.AddDays(4));
        AssertIs(ConversationStatus.WaitingForGuardian, Opened.AddDays(4), told: false);
    }

    [Fact]
    public void AGuardiansNextQuestion_WaitsSinceItsOwnMessage()
    {
        entry.MessageWritten(By(ParticipantSources.Supervisors), Opened.AddDays(1));

        entry.MessageWritten(By(ParticipantSources.Guardians), Opened.AddDays(2));

        AssertIs(ConversationStatus.WaitingForSupervisor, Opened.AddDays(2), told: false);
    }

    [Fact]
    public void AMessage_IsAnswered_OnceASupervisorRepliedAfterIt_OrClosed()
    {
        const string guardians = ParticipantSources.Guardians;
        Participant member = conversation.Add(CareTeamMember.Rule(ParticipantPermission.ReadAndWrite), Guid.CreateVersion7(), Guid.CreateVersion7(), Opened).Value!;
        Assert.False(entry.HasAnswered(By(guardians), Opened));

        entry.MessageWritten(By(ParticipantSources.Supervisors), Opened.AddDays(2));
        Assert.True(entry.HasAnswered(By(guardians), Opened));
        Assert.True(entry.HasAnswered(member, Opened.AddDays(1)));
        Assert.False(entry.HasAnswered(member, Opened.AddDays(3)));

        entry.MessageWritten(By(guardians), Opened.AddDays(4));
        Assert.False(entry.HasAnswered(By(guardians), Opened.AddDays(4)));

        entry.Close(Opened.AddDays(5));
        Assert.True(entry.HasAnswered(By(guardians), Opened.AddDays(4)));
        Assert.True(entry.HasAnswered(member, Opened.AddDays(3)));

        // In a closed one, what a member adds waits for the next time.
        Assert.False(entry.HasAnswered(member, Opened.AddDays(6)));
        entry.MessageWritten(By(ParticipantSources.Supervisors), Opened.AddDays(7));
        Assert.True(entry.HasAnswered(member, Opened.AddDays(6)));
        Assert.False(entry.HasAnswered(member, Opened.AddDays(8)));
        entry.Close(Opened.AddDays(9));
        Assert.True(entry.HasAnswered(member, Opened.AddDays(8)));

        // Hiding leaves the status.
        entry.MessageWritten(By(guardians), Opened.AddDays(10));
        entry.LeaveNothingToAnswer(Opened.AddDays(11));
        Assert.True(entry.HasAnswered(By(guardians), Opened.AddDays(10)));
        Assert.Equal(ConversationStatus.WaitingForSupervisor, entry.Status);

        // A Supervisor's own is no question.
        Assert.False(entry.HasAnswered(By(ParticipantSources.Supervisors), Opened));
    }

    [Fact]
    public void ASupervisorsMessageInAClosedOne_LeavesItClosed()
    {
        entry.Close(Opened);

        entry.MessageWritten(By(ParticipantSources.Supervisors), Opened.AddDays(1));

        Assert.Equal(ConversationStatus.Closed, entry.Status);
    }

    [Fact]
    public void AGuardiansMessage_OpensAClosedOneAgain_AndCountsFromThatMessage()
    {
        Assert.True(entry.TryMarkOverdueTold(Opened));
        entry.Close(Opened);

        entry.MessageWritten(By(ParticipantSources.Guardians), Opened.AddDays(5));

        AssertIs(ConversationStatus.WaitingForSupervisor, Opened.AddDays(5), told: false);
        Assert.True(entry.TryMarkOverdueTold(Opened.AddDays(5)));
    }

    [Fact]
    public void AMessageOfAnyOtherSource_ChangesNothing()
    {
        Participant other = By(ParticipantSources.OrganizationAdministrators);

        Assert.True(entry.TryMarkOverdueTold(Opened));
        entry.MessageWritten(other, Opened.AddDays(1));
        AssertIs(ConversationStatus.WaitingForSupervisor, Opened, told: true);

        entry.MessageWritten(By(ParticipantSources.Supervisors), Opened.AddDays(2));
        entry.MessageWritten(other, Opened.AddDays(3));
        AssertIs(ConversationStatus.WaitingForGuardian, Opened.AddDays(2), told: false);

        entry.Close(Opened);
        entry.MessageWritten(other, Opened.AddDays(4));
        AssertIs(ConversationStatus.Closed, Opened.AddDays(2), told: false);
    }

    [Fact]
    public void TheReminderMark_IsRefusedForAnotherWait_AndASecondTime()
    {
        Assert.False(entry.TryMarkOverdueTold(Opened.AddTicks(-1)));
        AssertIs(ConversationStatus.WaitingForSupervisor, Opened, told: false);

        Assert.True(entry.TryMarkOverdueTold(Opened));
        Assert.False(entry.TryMarkOverdueTold(Opened));
        Assert.True(entry.IsOverdueTold);
    }

    [Fact]
    public void TheReminderMark_IsRefusedWhenItDoesNotWaitForASupervisor()
    {
        entry.MessageWritten(By(ParticipantSources.Supervisors), Opened.AddDays(1));
        Assert.False(entry.TryMarkOverdueTold(Opened.AddDays(1)));

        entry.Close(Opened);
        Assert.False(entry.TryMarkOverdueTold(Opened.AddDays(1)));
        Assert.False(entry.IsOverdueTold);
    }

    [Fact]
    public void WhatWaitsForAGuardian_ClosesByItselfAt14Days_AndNotATickBefore()
    {
        DateTimeOffset answered = Opened.AddDays(1);
        entry.MessageWritten(By(ParticipantSources.Supervisors), answered);

        entry.CloseIfUnanswered(answered.AddDays(14).AddTicks(-1));
        AssertIs(ConversationStatus.WaitingForGuardian, answered, told: false);

        entry.CloseIfUnanswered(answered.AddDays(14));
        Assert.Equal(ConversationStatus.Closed, entry.Status);
    }

    [Fact]
    public void WhatWaitsForASupervisor_NeverClosesByItself()
    {
        entry.CloseIfUnanswered(Opened.AddYears(1));

        AssertIs(ConversationStatus.WaitingForSupervisor, Opened, told: false);
    }

    private Participant By(string source) => conversation.Participants.Single(p => p.Source == source);

    private void AssertIs(ConversationStatus status, DateTimeOffset waitingSince, bool told) =>
        Assert.Equal((status, waitingSince, told), (entry.Status, entry.WaitingSince, entry.IsOverdueTold));
}
