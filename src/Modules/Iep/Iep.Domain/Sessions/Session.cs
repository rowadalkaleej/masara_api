using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Domain.Sessions;

/// <summary>Stored and sent by name.</summary>
internal enum SessionStatus
{
    /// <summary>It is to be held. Only such a one is moved, renumbered or removed.</summary>
    Planned,

    /// <summary>Somebody records it and has not signed it.</summary>
    Draft,

    /// <summary>Signed, and something that it needs is missing.</summary>
    Incomplete,
    Complete,
    NotHeld,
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
}

/// <summary>What the record of a session says beside its results.</summary>
/// <param name="HeldDate">Null while nobody said it, like <paramref name="ActualMinutes"/>.</param>
/// <param name="InternalNote">For the staff.</param>
internal sealed record SessionDetails(DateOnly? HeldDate, int? ActualMinutes, string? SessionNote, string? InternalNote);

/// <summary>A Session of a session service (glossary: Session). It names the service, and the service names the IEP. It has a day at most, and never a
/// clock time. Not audited: an IEP can have thousands, its history has a line for each act, and what a Draft says is for few.</summary>
internal sealed class Session
{
    /// <summary>A sanity limit: one day.</summary>
    public const int MaxActualMinutes = 24 * 60;

    private readonly List<SessionResult> results = [];

    private Session()
    {
    }

    public Guid Id { get; private set; }
    public Guid SessionServiceId { get; private set; }

    /// <summary>Its place in the service, from 1: the 3 of "Session 3 of 24".</summary>
    public int Number { get; private set; }

    /// <summary>The user who gives it.</summary>
    public Guid ProviderId { get; private set; }

    /// <summary>How long it is planned to be.</summary>
    public int Minutes { get; private set; }
    public SessionStatus Status { get; private set; }

    /// <summary>Null while it has no day.</summary>
    public DateOnly? PlannedDate { get; private set; }

    /// <summary>A Room of the branch; null for none.</summary>
    public Guid? RoomId { get; private set; }
    public SessionPriority Priority { get; private set; }

    /// <summary>Since when it is running (glossary: Running session). Only of a Draft, and null once that was saved for later.</summary>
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

    /// <summary>PostgreSQL <c>xmin</c>, of the session alone: the version of the IEP does not move with it.</summary>
    public uint Version { get; private set; }

    /// <summary>One for each objective that was worked on. They are loaded before a move, and before <see cref="Missing"/> is asked.</summary>
    public IReadOnlyList<SessionResult> Results => results;

    public bool IsPlanned => Status == SessionStatus.Planned;

    /// <summary>What it still needs to be Complete. This is the one place for it.</summary>
    public IReadOnlyList<SessionGap> Missing
    {
        get
        {
            List<SessionGap> missing = [];
            if (results.Count == 0)
            {
                missing.Add(SessionGap.Result);
            }

            if (HeldDate is null)
            {
                missing.Add(SessionGap.HeldDate);
            }

            if (ActualMinutes is null)
            {
                missing.Add(SessionGap.ActualMinutes);
            }

            return missing;
        }
    }

    /// <summary>Why it is not started now; null when it can be. So for each of these refusals.</summary>
    public Error? StartRefusal => IsPlanned ? null : IepErrors.SessionAlreadyStarted;

    public Error? UndoStartRefusal => Status != SessionStatus.Draft ? IepErrors.SessionNotDraft
        : results.Count > 0 || SessionNote is not null || InternalNote is not null ? IepErrors.SessionHasRecord
        : null;

    public Error? RecordRefusal => Status switch
    {
        SessionStatus.Draft or SessionStatus.Incomplete => null,
        SessionStatus.Complete => IepErrors.SessionIsComplete,
        _ => IepErrors.SessionNotStarted,
    };

    public Error? SignRefusal => RecordRefusal ?? (Status == SessionStatus.Draft ? null : IepErrors.SessionAlreadySigned);

    public Error? CompleteRefusal => RecordRefusal ?? (Status == SessionStatus.Incomplete ? null : IepErrors.SessionNotSigned);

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
        ProviderId = GoesTo(service, today) ? service.ProviderId : ProviderId;
        (Number, Minutes) = (number, service.SessionMinutes);
    }

    /// <summary>It is no longer in the past, so the provider that the service has now gives it.</summary>
    /// <param name="day">Today or later; null for none.</param>
    public void PlanFor(DateOnly? day, SessionService service) => (PlannedDate, ProviderId) = (day, service.ProviderId);

    /// <summary>It is a Draft, and runs from now on.</summary>
    /// <param name="today">In the branch.</param>
    public void Start(DateOnly today, Guid by, DateTimeOffset now)
    {
        Require(StartRefusal);
        (Status, RunningSince, RecordedBy) = (SessionStatus.Draft, now, by);
        (HeldDate, ActualMinutes) = (PlannedDate < today ? PlannedDate : today, Minutes);
    }

    /// <summary>It is Planned as before, and takes what the service says by now.</summary>
    /// <param name="today">In the branch.</param>
    public void UndoStart(SessionService service, DateOnly today)
    {
        Require(UndoStartRefusal);
        (Status, RunningSince, RecordedBy, HeldDate, ActualMinutes) = (SessionStatus.Planned, null, null, null, null);
        Follow(service, Number, today);
    }

    /// <returns>Whether something changed. So for the next three.</returns>
    public bool Take(SessionDetails next)
    {
        Require(RecordRefusal);
        SessionDetails before = new(HeldDate, ActualMinutes, SessionNote, InternalNote);
        (HeldDate, ActualMinutes, SessionNote, InternalNote) = (next.HeldDate, next.ActualMinutes, next.SessionNote, next.InternalNote);
        return next != before;
    }

    /// <summary>The result of the objective, in place of the one that it has.</summary>
    public bool Take(IepObjective objective, ResultValue value)
    {
        Require(RecordRefusal);
        if (ResultOf(objective.Id) is not { } result)
        {
            results.Add(SessionResult.Of(Id, objective, value));
            return true;
        }

        bool isOther = result.Value != value;
        result.Take(value);
        return isOther;
    }

    /// <summary>These objectives were not worked on.</summary>
    public bool Clear(IReadOnlyCollection<Guid> objectiveIds)
    {
        Require(RecordRefusal);
        return results.RemoveAll(r => objectiveIds.Contains(r.ObjectiveId)) > 0;
    }

    public bool StopRunning()
    {
        bool wasRunning = RunningSince is not null;
        RunningSince = null;
        return wasRunning;
    }

    public SessionResult? ResultOf(Guid objectiveId) => results.Find(r => r.ObjectiveId == objectiveId);

    /// <summary>The record is theirs from now on.</summary>
    /// <returns>Whether it was somebody else's before.</returns>
    public bool GoOnBy(Guid userId)
    {
        bool isAnother = RecordedBy != userId;
        RecordedBy = userId;
        return isAnother;
    }

    /// <summary>It is Complete, or Incomplete while something is missing.</summary>
    public void Sign(Guid by, DateTimeOffset now)
    {
        Require(SignRefusal);
        StopRunning();
        (Status, SignedBy, SignedAt) = (Missing.Count == 0 ? SessionStatus.Complete : SessionStatus.Incomplete, by, now);
    }

    /// <summary>The signature stays as it is.</summary>
    public void Complete(Guid by, DateTimeOffset now)
    {
        Require(CompleteRefusal ?? (Missing.Count == 0 ? null : IepErrors.SessionMissing(Missing)));
        (Status, CompletedBy, CompletedAt) = (SessionStatus.Complete, by, now);
    }

    /// <summary>A handler asks for the refusal first, and answers with it.</summary>
    private static void Require(Error? refusal)
    {
        if (refusal is not null)
        {
            throw new InvalidOperationException(refusal.Description);
        }
    }
}
