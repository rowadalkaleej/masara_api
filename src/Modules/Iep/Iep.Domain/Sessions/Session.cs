using System.Linq.Expressions;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using SharedKernel;

namespace Iep.Domain.Sessions;

/// <summary>Stored and sent by name.</summary>
internal enum SessionStatus
{
    /// <summary>It is to be held. Only such a one is moved, renumbered or removed, gets a substitute, or is marked as Not held.</summary>
    Planned,

    /// <summary>Somebody records it and has not signed it.</summary>
    Draft,

    /// <summary>Signed, and something that it needs is missing.</summary>
    Incomplete,
    Complete,

    /// <summary>It did not take place, for a reason. Nothing is recorded in it.</summary>
    NotHeld,
}

/// <summary>Why a session was not held. Stored and sent by name.</summary>
internal enum NotHeldReason
{
    StudentAbsent,
    StaffAbsent,
    SchoolClosed,

    /// <summary>With a text that says it.</summary>
    Other,

    /// <summary>The IEP ended while it was Planned. Only the system gives it, and takes it back when the IEP is reopened.</summary>
    IepEnded,
}

/// <summary>How important it is to hold it. Stored and sent by name.</summary>
internal enum SessionPriority
{
    High,
    Normal,
    Low,
}

/// <summary>Something that a session needs before it is Complete. Sent by name.</summary>
internal enum SessionGap
{
    /// <summary>No objective has a result.</summary>
    Result,
    HeldDate,
    ActualMinutes,

    /// <summary>A required question of a session form has no answer.</summary>
    Answer,

    /// <summary>A file is not there that a session form or a Supervisor requires.</summary>
    File,
}

/// <summary>A Session of a session service (glossary: Session). It names the service, and the service names the IEP. It has a day at most, and never a
/// clock time. Not audited: an IEP can have thousands, its history has a line for each act, and what a Draft says is for few.</summary>
internal sealed class Session
{
    /// <summary>A sanity limit: one day.</summary>
    public const int MaxActualMinutes = 24 * 60;

    /// <summary>One that was entered more days than this after it was held was entered late. It is no setting.</summary>
    public const int LateAfterDays = 7;

    /// <summary>It runs for so many times its planned length at most. Then it was left open too long. It is no setting. The constraints
    /// ex_iep_sessions_running_teacher and ex_iep_sessions_running_room have it too, in the migration SessionGroups.</summary>
    private const int LongestRun = 2;

    /// <summary>What the guardians read, once a Supervisor shows them the sessions of the IEP: those that took place and those that did not. Not one that
    /// a Supervisor hides, nor what the end of the IEP took. This is the one place for it, for one session and for a query.</summary>
    public static readonly Expression<Func<Session, bool>> ReadByGuardians = s => !s.IsHiddenFromGuardians
        && (s.Status == SessionStatus.Complete || s.Status == SessionStatus.NotHeld && s.NotHeldReason != Sessions.NotHeldReason.IepEnded);

    /// <summary>A Draft or an Incomplete one. Once its IEP ended it is unfinished: it stays, and never counts. Also for a query.</summary>
    public static readonly Expression<Func<Session, bool>> InWork = s => s.Status == SessionStatus.Draft || s.Status == SessionStatus.Incomplete;

    /// <summary>It took place: somebody signed it, also while something is missing. A Draft that nobody signed does not say so.</summary>
    public static readonly Expression<Func<Session, bool>> WasHeld = s => s.Status == SessionStatus.Incomplete || s.Status == SessionStatus.Complete;

    /// <summary>Whether it is running (glossary: Running session) at a moment. From the end of its longest run on it is not. This is the one place for it:
    /// <see cref="IsRunning"/> for one session, and <see cref="RunningAt"/> for a query.</summary>
    private static readonly Expression<Func<Session, DateTimeOffset, bool>> Runs =
        (s, now) => s.RunningSince != null && now < s.RunningSince.Value.AddMinutes(LongestRun * s.Minutes);

    private static readonly Func<Session, DateTimeOffset, bool> AreRunning = Runs.Compile();
    private static readonly Func<Session, bool> AreReadByGuardians = ReadByGuardians.Compile();
    private static readonly Func<Session, bool> AreInWork = InWork.Compile();

    private readonly List<SessionResult> results = [];
    private readonly List<SessionAnswer> answers = [];

    private Session()
    {
    }

    public Guid Id { get; private set; }
    public Guid SessionServiceId { get; private set; }

    /// <summary>Its place in the service, from 1: the 3 of "Session 3 of 24".</summary>
    public int Number { get; private set; }

    /// <summary>The user whose session it is, by its service. That stays so while somebody else holds it.</summary>
    public Guid ProviderId { get; private set; }

    /// <summary>Who holds it in place of the provider (glossary: Substitute); null for nobody.</summary>
    public Guid? SubstituteId { get; private set; }

    /// <summary>Who holds it. Every rule about who records it goes by this. <see cref="HeldBy"/> is the same for a query, in words of its own: this one
    /// could not use the indexes on the two columns.</summary>
    public Guid HolderId => SubstituteId ?? ProviderId;

    /// <summary>How long it is planned to be.</summary>
    public int Minutes { get; private set; }
    public SessionStatus Status { get; private set; }

    /// <summary>Null while it has no day.</summary>
    public DateOnly? PlannedDate { get; private set; }

    /// <summary>A Room of the branch; null for none.</summary>
    public Guid? RoomId { get; private set; }
    public SessionPriority Priority { get; private set; }

    /// <summary>Its number among those of who holds it on that day, by the rule of <see cref="DayList"/>. A suggestion only. Null without a day.</summary>
    public int? DayOrder { get; private set; }

    /// <summary>The sessions of other students that who holds it runs together with it (glossary: Group session); null for none. They share the day, who holds
    /// them and the Room. One that was started stays in it: that is how it was held.</summary>
    public Guid? GroupId { get; private set; }

    /// <summary>The last group that it left, with <see cref="FormerGroupDay"/>. It counts only while the session is of that day: <see cref="GroupsOfItsDay"/>. So it can
    /// stand beside <see cref="GroupId"/>, which is of another day then.</summary>
    public Guid? FormerGroupId { get; private set; }

    /// <summary>The day of that group; null without one.</summary>
    public DateOnly? FormerGroupDay { get; private set; }

    /// <summary>It left that group because it was marked as Not held, or because no other one was left. So it comes back once the other ones do.</summary>
    public bool ReturnsToGroup { get; private set; }

    /// <summary>The session of a student who was erased was in its group, and nobody had said that they were not there. Nobody can any more.</summary>
    public bool HadErasedPartner { get; private set; }

    /// <summary>It was held together with others, or nothing says that it was not: <see cref="CountsAsHeldWith"/>. What was filmed in it can show them. Only of one
    /// that was started.</summary>
    public bool WasHeldInGroup { get; private set; }

    /// <summary>Since it was read something happened to it that ends any group it is in, here or in a draft Class Schedule. It does not say that there was one.
    /// Not stored: who saves the change looks for the group and sees to the others.</summary>
    public bool LeavesAnyGroup { get; private set; }

    /// <summary>Since when it is doubtful that who holds it can hold it on its day: it came to them with the service and they had no room for it or were absent,
    /// or they lost their access to the student. Whether that is still so is asked anew each time. Null when nothing of it happened. With another day or another
    /// person it is over.</summary>
    public DateTimeOffset? HolderInDoubtSince { get; private set; }

    /// <summary>Since when it is open: started, and not yet saved for later or signed. Only of a Draft. One that is open is running, or was left open too
    /// long.</summary>
    public DateTimeOffset? RunningSince { get; private set; }

    /// <summary>The day it really took place. The planned date stays beside it.</summary>
    public DateOnly? HeldDate { get; private set; }

    /// <summary>How long it really was. The planned length stays beside it.</summary>
    public int? ActualMinutes { get; private set; }
    public string? SessionNote { get; private set; }
    public string? InternalNote { get; private set; }

    /// <summary>Who changed the record last, or started it. Null while it is Planned.</summary>
    public Guid? RecordedBy { get; private set; }

    /// <summary>The signature; null before it, like its moment.</summary>
    public Guid? SignedBy { get; private set; }
    public DateTimeOffset? SignedAt { get; private set; }

    /// <summary>Who completed it after it was signed as Incomplete. Null when the signature itself made it Complete.</summary>
    public Guid? CompletedBy { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>Only of one that was not held, like its moment.</summary>
    public NotHeldReason? NotHeldReason { get; private set; }

    /// <summary>Only of <see cref="Sessions.NotHeldReason.Other"/>.</summary>
    public string? NotHeldText { get; private set; }

    /// <summary>Null when the system did it, because the IEP ended.</summary>
    public Guid? NotHeldBy { get; private set; }
    public DateTimeOffset? NotHeldAt { get; private set; }

    /// <summary>A Supervisor keeps it from the guardians, also while they read the others.</summary>
    public bool IsHiddenFromGuardians { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>, of the session alone: the version of the IEP does not move with it.</summary>
    public uint Version { get; private set; }

    /// <summary>One for each objective that was worked on. They are loaded before a move, and before <see cref="MissingWith"/> is asked.</summary>
    public IReadOnlyList<SessionResult> Results => results;

    /// <summary>One for each question that was answered. They are loaded together with the results.</summary>
    public IReadOnlyList<SessionAnswer> Answers => answers;

    public bool IsPlanned => Status == SessionStatus.Planned;

    public bool IsInWork => AreInWork(this);

    public bool IsSigned => SignedAt is not null;

    /// <summary>The questions and files of its session forms are asked: not once it is Complete, nor when it was not held.</summary>
    public bool AsksItsForm => IsPlanned || IsInWork;

    public bool IsReadByGuardians => AreReadByGuardians(this);

    public SessionPlan Plan => new(PlannedDate, RoomId, Priority);

    public SessionDetails Details => new(HeldDate, ActualMinutes, SessionNote, InternalNote);

    /// <summary>What its record still needs to be that of a Complete session. <see cref="MissingWith"/> has the rest.</summary>
    public IReadOnlyList<SessionGap> Missing => MissingIn(results.Count, HeldDate, ActualMinutes);

    /// <summary>Why it is not started now; null when it can be. So for each of these refusals.</summary>
    public Error? StartRefusal => IsPlanned ? null : IepErrors.SessionAlreadyStarted;

    /// <summary>Why it is not entered as already held; null when it can be.</summary>
    /// <param name="today">In the branch.</param>
    public Error? EnterAsHeldRefusal(DateOnly today) => StartRefusal ?? (PlannedDate > today ? IepErrors.SessionDayToCome : null);

    public Error? UndoStartRefusal => Status != SessionStatus.Draft ? IepErrors.SessionNotDraft
        : results.Count > 0 || answers.Count > 0 || SessionNote is not null || InternalNote is not null ? IepErrors.SessionHasRecord
        : null;

    public Error? RecordRefusal => Status switch
    {
        SessionStatus.Draft or SessionStatus.Incomplete => null,
        SessionStatus.Complete => IepErrors.SessionIsComplete,
        _ => IepErrors.SessionNotStarted,
    };

    public Error? SignRefusal => RecordRefusal ?? (Status == SessionStatus.Draft ? null : IepErrors.SessionAlreadySigned);

    public Error? CompleteRefusal => RecordRefusal ?? (Status == SessionStatus.Incomplete ? null : IepErrors.SessionNotSigned);

    /// <summary>Why it gets no other day, Room, priority or order.</summary>
    public Error? PlanRefusal => IsPlanned ? null : IepErrors.SessionNotPlanned;

    public Error? NotHeldRefusal => IsPlanned ? null : IepErrors.SessionNotPlanned;

    /// <summary>What the end of the IEP took comes back with the IEP, and by nobody's hand.</summary>
    public Error? SetBackRefusal =>
        Status == SessionStatus.NotHeld && NotHeldReason != Sessions.NotHeldReason.IepEnded ? null : IepErrors.SessionNotMarkedNotHeld;

    public Error? SubstituteRefusal => IsPlanned ? null : IepErrors.SessionNotPlanned;

    /// <summary>Before it is Complete it is recorded freely.</summary>
    public Error? ChangeRefusal => Status == SessionStatus.Complete ? null : IepErrors.SessionChangeOnCompleteOnly;

    /// <summary>Why it takes no file: from the start on it does, also once it is Complete.</summary>
    public Error? FileRefusal => Status == SessionStatus.Complete ? null : RecordRefusal;

    /// <summary>Why no Supervisor asks for a file in it, nor takes that back: a Complete one would no longer be Complete.</summary>
    public Error? RequireFileRefusal => Status switch
    {
        SessionStatus.Complete => IepErrors.SessionIsComplete,
        SessionStatus.NotHeld => IepErrors.SessionNotPlanned,
        _ => null,
    };

    /// <summary>All that it still needs to be Complete.</summary>
    public IReadOnlyList<SessionGap> MissingWith(AskedOfSession form) =>
    [
        .. Missing,
        .. form.MissingQuestions.Count > 0 ? new[] { SessionGap.Answer } : [],
        .. form.MissingFiles.Count > 0 ? new[] { SessionGap.File } : [],
    ];

    /// <summary>What a record needs to be that of a Complete session. This is the one place for it.</summary>
    /// <param name="results">How many objectives have one.</param>
    public static IReadOnlyList<SessionGap> MissingIn(int results, DateOnly? heldDate, int? actualMinutes)
    {
        List<SessionGap> missing = [];
        if (results == 0)
        {
            missing.Add(SessionGap.Result);
        }

        if (heldDate is null)
        {
            missing.Add(SessionGap.HeldDate);
        }

        if (actualMinutes is null)
        {
            missing.Add(SessionGap.ActualMinutes);
        }

        return missing;
    }

    /// <summary>Those that this person holds.</summary>
    public static Expression<Func<Session, bool>> HeldBy(Guid userId) =>
        s => s.SubstituteId == userId || s.SubstituteId == null && s.ProviderId == userId;

    /// <summary>Those that are running at this moment.</summary>
    public static Expression<Func<Session, bool>> RunningAt(DateTimeOffset now)
    {
        // As a variable that the query captures, so that it is a parameter in SQL.
        Expression<Func<DateTimeOffset>> moment = () => now;
        return Expression.Lambda<Func<Session, bool>>(new Replacement(Runs.Parameters[1], moment.Body).Visit(Runs.Body), Runs.Parameters[0]);
    }

    public bool IsRunning(DateTimeOffset now) => AreRunning(this, now);

    /// <summary>When its longest run is over, from which moment on it is left open too long. Null when it is not open.</summary>
    public DateTimeOffset? LongestRunEndsAt => RunningSince?.AddMinutes(LongestRun * Minutes);

    /// <summary>Nobody saved it, and it no longer counts as running (glossary: Left open too long).</summary>
    public bool IsLeftOpenTooLong(DateTimeOffset now) => RunningSince is not null && !IsRunning(now);

    /// <summary>Those that need recording, when their IEP is Active: the day has passed, and nobody said what became of them.
    /// <see cref="NeedsRecording"/> is the same for one session. It depends on the day, so it cannot be compiled once for both.</summary>
    /// <param name="today">In the branch.</param>
    public static Expression<Func<Session, bool>> NeedsRecordingOn(DateOnly today) => s => s.Status == SessionStatus.Planned && s.PlannedDate < today;

    /// <param name="today">In the branch.</param>
    public bool NeedsRecording(DateOnly today) => IsPlanned && PlannedDate < today;

    /// <param name="entryDate">The day of the signature, in the branch; null before it.</param>
    public bool IsEnteredLate(DateOnly? entryDate) => entryDate?.DayNumber - HeldDate?.DayNumber > LateAfterDays;

    public static Session Of(SessionService service, int number) =>
        new()
        {
            Id = Guid.CreateVersion7(), SessionServiceId = service.Id, Number = number, ProviderId = service.ProviderId, Minutes = service.SessionMinutes,
            Status = SessionStatus.Planned, Priority = SessionPriority.Normal,
        };

    /// <summary>Whether it goes to the provider that the service has now. One whose day has passed stays: who had it can have held it.</summary>
    /// <param name="today">In the branch.</param>
    public bool GoesTo(SessionService service, DateOnly today) => ProviderId != service.ProviderId && !(PlannedDate < today);

    /// <summary>Takes what the service says now.</summary>
    /// <param name="today">In the branch.</param>
    public void Follow(SessionService service, int number, DateOnly today)
    {
        bool hasAnotherHolder = GoesTo(service, today) && GiveTo(service.ProviderId);
        if (hasAnotherHolder || !service.IsGroup)
        {
            LeaveGroup(today);
        }

        (Number, Minutes) = (number, service.SessionMinutes);
    }

    /// <summary>As the history names it: with its service and who gives that now, and its number.</summary>
    public IepValue Named(SessionService service, IepValue provider)
    {
        IepValue of = service.Named(provider);
        return new IepValue(null, $"{of.Ar}, {Number}", $"{of.En}, {Number}");
    }

    /// <summary>Who holds it once it has this day. With another day than it has it is no longer in the past, so the provider that the service has now
    /// gives it.</summary>
    /// <param name="day">Null for none.</param>
    public Guid HolderOn(DateOnly? day, SessionService service) =>
        day == PlannedDate ? HolderId : SubstituteId is { } substitute && substitute != service.ProviderId ? substitute : service.ProviderId;

    /// <summary>The one way to its day, Room and priority. Without a day it has no Room and no order, and keeps its priority. With another day it leaves its
    /// group.</summary>
    /// <param name="plan">Its day is today or later when it is another one.</param>
    /// <param name="order">Of the day; null without one.</param>
    /// <param name="today">In the branch.</param>
    public void PlanFor(SessionPlan plan, int? order, SessionService service, DateOnly today)
    {
        Require(PlanRefusal);
        if (plan.Day != PlannedDate)
        {
            GiveTo(service.ProviderId);
            LeaveGroup(today);
            HolderInDoubtSince = null;
        }

        (PlannedDate, Priority) = (plan.Day, plan.Priority);
        (RoomId, DayOrder) = plan.Day is null ? (null, null) : (plan.RoomId, order);
    }

    public void SetDayOrder(int order)
    {
        Require(PlanRefusal);
        DayOrder = order;
    }

    /// <summary>It is run together with the others of the group from now on. A person who puts it there says that it is in no other one on that day.</summary>
    /// <param name="today">In the branch.</param>
    public void JoinGroup(Guid groupId, DateOnly today)
    {
        Require(PlanRefusal);
        if (GroupId != groupId)
        {
            LeaveGroup(today);
            if (FormerGroupDay == PlannedDate)
            {
                ForgetGroup();
            }

            (GroupId, ReturnsToGroup) = (groupId, false);
        }
    }

    /// <summary>It keeps its day, and a Supervisor may have to decide on it.</summary>
    public void DoubtHolder(DateTimeOffset now) => HolderInDoubtSince = now;

    /// <summary>It keeps its day. The Room is of a branch in which its student is no longer. A move takes it off by itself. One that moved before that was so has it
    /// still: whoever reads the session leaves it out, and it goes from the row with the next change of the session.</summary>
    public void LeaveRoom() => RoomId = null;

    /// <summary>It is in the group no longer. From its day on it keeps which group it was, because it can have been held in it. So does one that was started, whatever
    /// its day, and one that comes back with the others. When a person takes it out before its day, it has nothing to do with the others any more.</summary>
    /// <param name="today">In the branch.</param>
    /// <param name="returns">It comes back with the others.</param>
    public void LeaveGroup(DateOnly today, bool returns = false)
    {
        if (!returns && RecordedBy is null && !(PlannedDate <= today))
        {
            if (FormerGroupDay == PlannedDate)
            {
                ForgetGroup();
            }
        }
        else if (GroupId is not null)
        {
            (FormerGroupId, FormerGroupDay, ReturnsToGroup) = (GroupId, PlannedDate, returns);
        }

        (GroupId, LeavesAnyGroup) = (null, true);
    }

    /// <summary>It is in the group again that it left.</summary>
    /// <param name="roomId">Of the group; null for none. One that was started keeps its own.</param>
    public void ReturnToGroup(Guid groupId, Guid? roomId)
    {
        (GroupId, FormerGroupId, FormerGroupDay, ReturnsToGroup) = (groupId, null, null, false);
        if (IsPlanned)
        {
            RoomId = roomId;
        }
    }

    private void ForgetGroup() => (FormerGroupId, FormerGroupDay, ReturnsToGroup, HadErasedPartner) = (null, null, false, false);

    /// <summary>The group that it is in, and the one that it left when it is planned for the day of that or was held on it. No group is of two days.</summary>
    public IReadOnlyList<Guid> GroupsOfItsDay() =>
        [.. new[] { GroupId, FormerGroupDay is { } day && (day == PlannedDate || day == HeldDate) ? FormerGroupId : null }.OfType<Guid>()];

    /// <summary>Its day has come, and it is or was in a group on that. So it is not removed when there are fewer sessions: it can have been held, and the others of the
    /// group could not know it any more.</summary>
    /// <param name="today">In the branch.</param>
    public bool StaysForItsGroup(DateOnly today) => PlannedDate <= today && GroupsOfItsDay().Count > 0;

    /// <summary>It was in one group with it.</summary>
    public bool WasTogetherWith(Session other) => GroupsOfItsDay().Intersect(other.GroupsOfItsDay()).Any();

    /// <summary>Whether it counts as held in a group, once it was started. It was alone only when a person marked every other one of its group as Not held. One that is
    /// Planned proves nothing, and neither does one that the end of its IEP took. This is the one place for it.</summary>
    /// <param name="others">Not itself. Those that were in no group with it do not count.</param>
    public bool CountsAsHeldWith(IEnumerable<Session> others) =>
        HadErasedPartner && GroupsOfItsDay().Count > 0
            || others.Any(o => WasTogetherWith(o) && o is not { Status: SessionStatus.NotHeld, NotHeldBy: not null });

    /// <summary>Of one that was started.</summary>
    public void SetHeldInGroup(bool wasHeldInGroup) => WasHeldInGroup = wasHeldInGroup;

    /// <param name="userId">Not the provider; null for nobody.</param>
    /// <param name="today">In the branch.</param>
    public void SetSubstitute(Guid? userId, DateOnly today)
    {
        Require(SubstituteRefusal);
        if (SetHolder(ProviderId, userId))
        {
            LeaveGroup(today);
        }
    }

    /// <summary>Its day, its provider and its substitute stay. It leaves its group.</summary>
    /// <param name="text">Of <see cref="Sessions.NotHeldReason.Other"/>, and of no other reason.</param>
    /// <param name="today">In the branch.</param>
    public void MarkNotHeld(NotHeldReason reason, string? text, Guid by, DateTimeOffset now, DateOnly today)
    {
        Require(NotHeldRefusal);
        LeaveGroup(today, returns: true);
        (Status, NotHeldReason, NotHeldText, NotHeldBy, NotHeldAt) = (SessionStatus.NotHeld, reason, text, by, now);
    }

    /// <summary>It is Planned as before, and takes what the service says by now, as after a start that was undone. Whether it is in its group
    /// again is for who knows the others.</summary>
    /// <param name="today">In the branch.</param>
    public void SetBack(SessionService service, DateOnly today)
    {
        Require(SetBackRefusal);
        (Status, NotHeldReason, NotHeldText, NotHeldBy, NotHeldAt) = (SessionStatus.Planned, null, null, null, null);
        Follow(service, Number, today);
    }

    /// <summary>In any status.</summary>
    public void HideFromGuardians(bool isHidden) => IsHiddenFromGuardians = isHidden;

    /// <summary>It is a Draft, is held today whatever its planned date, and runs from now on.</summary>
    /// <param name="today">In the branch.</param>
    public void Start(DateOnly today, Guid by, DateTimeOffset now)
    {
        Require(StartRefusal);
        (Status, RunningSince, RecordedBy, HeldDate, ActualMinutes) = (SessionStatus.Draft, now, by, today, Minutes);
        SetHeldInGroup(GroupsOfItsDay().Count > 0);
    }

    /// <summary>It is a Draft of a session that took place before: on its planned date, or today without one. It does not run.</summary>
    /// <param name="today">In the branch.</param>
    public void EnterAsHeld(DateOnly today, Guid by)
    {
        Require(EnterAsHeldRefusal(today));
        (Status, RecordedBy, HeldDate, ActualMinutes) = (SessionStatus.Draft, by, PlannedDate ?? today, Minutes);
        SetHeldInGroup(GroupsOfItsDay().Count > 0);
    }

    /// <summary>It is Planned as before, and takes what the service says by now.</summary>
    /// <param name="today">In the branch.</param>
    public void UndoStart(SessionService service, DateOnly today)
    {
        Require(UndoStartRefusal);
        (Status, RunningSince, RecordedBy, HeldDate, ActualMinutes) = (SessionStatus.Planned, null, null, null, null);
        WasHeldInGroup = false;
        Follow(service, Number, today);
    }

    /// <summary>What somebody records before it is Complete.</summary>
    /// <returns>Whether something changed.</returns>
    public bool Take(RecordEdit edit)
    {
        Require(RecordRefusal);
        return Write(edit);
    }

    /// <summary>What a Supervisor changes on a Complete one, or accepts. The signature stays as it is.</summary>
    public void Change(RecordEdit edit)
    {
        Require(ChangeRefusal);
        Write(edit);
        Require(Missing.Count == 0 ? null : IepErrors.SessionMissing(Missing));
    }

    /// <returns>Whether it was open.</returns>
    public bool StopRunning()
    {
        bool wasOpen = RunningSince is not null;
        RunningSince = null;
        return wasOpen;
    }

    public SessionResult? ResultOf(Guid objectiveId) => results.Find(r => r.ObjectiveId == objectiveId);

    /// <summary>What it says about the objective: blank when that was not worked on.</summary>
    public ResultValue ValueOf(Guid objectiveId) => ResultOf(objectiveId)?.Value ?? ResultValue.Blank;

    /// <summary>Null when the question was not answered.</summary>
    public SessionAnswer? AnswerTo(Guid questionId) => answers.Find(a => a.QuestionId == questionId);

    /// <param name="userId">Who recorded last.</param>
    /// <returns>Whether it was somebody else before.</returns>
    public bool SetRecorder(Guid userId)
    {
        bool isAnother = RecordedBy != userId;
        RecordedBy = userId;
        return isAnother;
    }

    /// <summary>It is Complete, or Incomplete while something is missing.</summary>
    /// <param name="form">With what is missing of it.</param>
    public void Sign(AskedOfSession form, Guid by, DateTimeOffset now)
    {
        Require(SignRefusal);
        StopRunning();
        (Status, SignedBy, SignedAt) = (MissingWith(form).Count == 0 ? SessionStatus.Complete : SessionStatus.Incomplete, by, now);
    }

    /// <summary>The signature stays as it is.</summary>
    /// <param name="form">With what is missing of it.</param>
    public void Complete(AskedOfSession form, Guid by, DateTimeOffset now)
    {
        Require(CompleteRefusal ?? (MissingWith(form) is { Count: > 0 } missing ? IepErrors.SessionMissing(missing) : null));
        (Status, CompletedBy, CompletedAt) = (SessionStatus.Complete, by, now);
    }

    /// <returns>Whether something changed.</returns>
    private bool Write(RecordEdit edit)
    {
        SessionDetails before = Details;
        (HeldDate, ActualMinutes, SessionNote, InternalNote) = edit.Details;
        foreach (ResultEdit next in edit.Results)
        {
            if (next.Value == ResultValue.Blank)
            {
                results.RemoveAll(r => r.ObjectiveId == next.Objective.Id);
            }
            else if (ResultOf(next.Objective.Id) is { } result)
            {
                result.Take(next.Value);
            }
            else
            {
                results.Add(SessionResult.Of(Id, next));
            }
        }

        foreach (AnswerEdit next in edit.Answers)
        {
            if (next.Text is null)
            {
                answers.RemoveAll(a => a.QuestionId == next.Question.Id);
            }
            else if (AnswerTo(next.Question.Id) is { } answer)
            {
                answer.Take(next);
            }
            else
            {
                answers.Add(SessionAnswer.Of(Id, next));
            }
        }

        return edit.Results.Count > 0 || edit.Answers.Count > 0 || edit.Details != before;
    }

    /// <summary>Nobody stands in for themselves: a substitute who becomes the provider is no substitute any more.</summary>
    /// <returns>Whether somebody else holds it by that.</returns>
    private bool GiveTo(Guid providerId) => SetHolder(providerId, SubstituteId == providerId ? null : SubstituteId);

    /// <returns>Whether somebody else holds it by that. A group has one person who holds it, so then the session leaves it.</returns>
    private bool SetHolder(Guid providerId, Guid? substituteId)
    {
        Guid before = HolderId;
        (ProviderId, SubstituteId) = (providerId, substituteId);
        bool isAnother = HolderId != before;
        if (isAnother)
        {
            HolderInDoubtSince = null;
        }

        return isAnother;
    }

    /// <summary>A handler asks for the refusal first, and answers with it.</summary>
    private static void Require(Error? refusal)
    {
        if (refusal is not null)
        {
            throw new InvalidOperationException(refusal.Description);
        }
    }

    private sealed class Replacement(ParameterExpression parameter, Expression by) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? by : base.VisitParameter(node);
    }
}
