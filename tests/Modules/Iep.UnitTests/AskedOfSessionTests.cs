using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;

namespace Iep.UnitTests;

/// <summary>What a session still misses of what its session forms and a Supervisor ask, and which session was held in a group.</summary>
public sealed class AskedOfSessionTests
{
    private static readonly DateTimeOffset Ten = new(2030, 1, 15, 10, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Tuesday = new(2030, 1, 15);
    private static readonly Guid Mohamed = Guid.CreateVersion7();
    private static readonly AskedQuestion Slept = new(Guid.CreateVersion7(), "نام؟", "Slept?", QuestionTiming.BeforeSession, IsRequired: true);
    private static readonly AskedQuestion Mood = new(Guid.CreateVersion7(), "المزاج؟", "Mood?", QuestionTiming.BeforeSession, IsRequired: false);

    private readonly SessionService service = SessionService.Add(
        Guid.CreateVersion7(), new SessionServiceTerms(new PickedEntry(Guid.Empty, "SPEECH", "نطق", "Speech"), ServiceMode.Both, 2, 45, true, null, null), Mohamed,
        new IepValue(null, "محمد", "Mohamed"), Mohamed, Ten).Service;

    /// <summary>Two photos are asked for by forms and one by a Supervisor.</summary>
    [Theory]
    [InlineData("", 3)]
    [InlineData("Photo", 2)]
    [InlineData("Photo Photo Photo", 0)]
    [InlineData("Photo Photo Photo Photo", 0)]
    [InlineData("Video Audio ReportFile", 3)]
    public void EachRequiredFile_NeedsOneOfItsKindOfItsOwn(string there, int missing)
    {
        Session session = Started();
        var bySupervisor =RequiredFile.Of(session.Id, SessionFileKind.Photo, Mohamed, Ten);
        SessionFileKind[] files = [.. there.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<SessionFileKind>)];

        var asked = AskedOfSession.Of(session, [], [SessionFileKind.Photo, SessionFileKind.Photo], [bySupervisor], files);

        Assert.Equal((3, missing), (asked.Files.Count, asked.MissingFiles.Count));
        Assert.Equal(missing > 0, session.MissingWith(asked).Contains(SessionGap.File));
        Assert.Single(asked.Files, f => f.ById == bySupervisor.Id);
    }

    [Fact]
    public void OnlyARequiredQuestionWithoutAnAnswer_IsMissing()
    {
        Session session = Started();
        Assert.Equal([Slept], Ask(session).MissingQuestions);

        session.Take(Edit(new AnswerEdit(Mood, "هادئ", Ten)));
        Assert.Contains(SessionGap.Answer, session.MissingWith(Ask(session)));
        session.Take(Edit(new AnswerEdit(Slept, "نعم", Ten)));
        Assert.DoesNotContain(SessionGap.Answer, session.MissingWith(Ask(session)));

        // One that is asked no longer shows its answer, and is not required.
        var later =AskedOfSession.Of(session, [Mood], [], [], []);
        Assert.Equal([Mood.Id, Slept.Id], later.Questions.Select(q => q.Id));
        Assert.False(later.Questions[1].IsRequired);

        session.Take(Edit(new AnswerEdit(Slept, null, Ten)));
        Assert.Equal([Slept], Ask(session).MissingQuestions);
    }

    [Fact]
    public void TheMarkOfAGroup_IsSetByTheStart_AndOutlivesTheGroup()
    {
        Session session = Planned();
        session.JoinGroup(Guid.CreateVersion7(), Tuesday);
        Assert.False(session.WasHeldInGroup);

        session.Start(Tuesday, Mohamed, Ten);
        session.LeaveGroup(Tuesday);
        Assert.True(session.WasHeldInGroup);

        session.UndoStart(service, Tuesday);
        Assert.False(session.WasHeldInGroup);

        // It is still its day, so it still knows the group.
        session.EnterAsHeld(Tuesday, Mohamed);
        Assert.True(session.WasHeldInGroup);
    }

    private static AskedOfSession Ask(Session session) => AskedOfSession.Of(session, [Slept, Mood], [], [], []);

    private static RecordEdit Edit(params AnswerEdit[] answers) => new(new SessionDetails(Tuesday, 45, null, null), [], answers);

    private Session Planned()
    {
        var session = Session.Of(service, 1);
        session.PlanFor(new SessionPlan(Tuesday, null, SessionPriority.Normal), 1, service, Tuesday);
        return session;
    }

    private Session Started()
    {
        Session session = Planned();
        session.Start(Tuesday, Mohamed, Ten);
        return session;
    }
}
