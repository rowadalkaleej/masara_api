using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;

namespace Conversations.UnitTests;

/// <summary>The done marks of an activity, once one was taken off as well.</summary>
public class ActivityRequestTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid Father = Guid.CreateVersion7();
    private static readonly Guid Aunt = Guid.CreateVersion7();

    private readonly ActivityRequest request = ActivityRequest.For(
        Conversation.Open(Guid.CreateVersion7(), "title", InboxParticipants.Rules, Guid.CreateVersion7(), Now), Guid.CreateVersion7(),
        [new ActivityTerms(Guid.CreateVersion7(), new SentText("هدف", null), new SentText("نشاط", null), null)]);

    [Fact]
    public void AnActivity_HasOneMarkAtATime_AndKeepsTheOnesThatWereTakenOff()
    {
        RequestedActivity activity = request.Activities[0];
        DoneMark first = request.MarkDone(activity.Id, Father, "  ", null, Now).Value!;
        Assert.Null(first.Note);
        Assert.Equal(ConversationsErrors.AlreadyDone, request.MarkDone(activity.Id, Aunt, null, null, Now).Error);

        Assert.True(request.RemoveMark(first.Id, Aunt, Now.AddHours(1)).IsSuccess);
        Assert.Null(activity.Done);
        Assert.Equal(ConversationsErrors.DoneMarkRemoved, request.RemoveMark(first.Id, Father, Now.AddHours(2)).Error);

        DoneMark second = request.MarkDone(activity.Id, Aunt, " ملاحظة ", null, Now.AddHours(3)).Value!;
        Assert.Equal(second, activity.Done);
        Assert.Equal("ملاحظة", second.Note);
        Assert.Equal([(first.Id, Aunt), (second.Id, null)], activity.Marks.Select(m => (m.Id, m.RemovedBy)));
    }
}
