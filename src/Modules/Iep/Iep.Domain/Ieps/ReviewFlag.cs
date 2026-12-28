using System.Linq.Expressions;
using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>Which rule raised a flag. Stored and sent by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum ReviewFlagKind
{
    /// <summary>None of the last results is better than the best one before them.</summary>
    NoImprovement,

    /// <summary>It was not worked on in a session for some time.</summary>
    NoSession,
}

/// <summary>That somebody answered or dismissed a flag. From then on its rule counts anew.</summary>
/// <param name="On">The day in the branch.</param>
internal sealed record CountsAnew(DateTimeOffset At, DateOnly On)
{
    /// <summary>Whether the session was held since. One that was held earlier is not, whenever it was entered or completed.</summary>
    public bool IsBefore(ProgressPoint point) => point.HeldDate > On || point.HeldDate == On && point.SignedAt > At;
}

/// <summary>The two rules behind the flags, as they are for one objective.</summary>
/// <param name="Sessions">Null: that rule is off.</param>
/// <param name="Days">The same.</param>
/// <param name="CountsFrom">The day from which the days count while the objective has no session.</param>
/// <param name="NotBefore">The days count from no earlier day than this, also when the last session was before it: the last reopening of the objective or of its
/// IEP. Null without one.</param>
internal sealed record ReviewRules(int? Sessions, int? Days, DateOnly CountsFrom, DateOnly? NotBefore)
{
    /// <summary>Whether the rule says that somebody should look. Whether the objective is still worked on is not asked here.</summary>
    /// <param name="lastHeld">The day of the last session in which it was worked on (<see cref="Domain.Sessions.Session.WasHeld"/>). Null when there was none.</param>
    /// <param name="anew">Null when nobody answered or dismissed it.</param>
    /// <param name="today">In the branch.</param>
    public bool Holds(ReviewFlagKind kind, ObjectiveProgress progress, DateOnly? lastHeld, CountsAnew? anew, DateOnly today)
    {
        if (kind == ReviewFlagKind.NoImprovement)
        {
            return Sessions is { } sessions && progress.IsWithoutImprovement(sessions, anew);
        }

        DateOnly from = new[] { lastHeld ?? CountsFrom, NotBefore, anew?.On }.Max()!.Value;
        return today.DayNumber - from.DayNumber >= Days;
    }
}

/// <summary>That an objective needs review (glossary: Needs review), by one of the two rules. It changes nothing about the objective. It is open until the rule no
/// longer holds, or until somebody dismisses it. An answer leaves it open, and nobody has to do anything about it until the rule holds once more for what came
/// since. The same rule can raise another one after it.</summary>
internal sealed class ReviewFlag : IAuditable
{
    /// <summary>Those that are open. This is the one place for it, for one flag and for a query.</summary>
    public static readonly Expression<Func<ReviewFlag, bool>> Open = f => f.ClearedAt == null && f.DismissedAt == null;

    /// <summary>The open ones that somebody has to answer or dismiss. The same.</summary>
    public static readonly Expression<Func<ReviewFlag, bool>> Waiting =
        f => f.ClearedAt == null && f.DismissedAt == null && (f.AnsweredAt == null || f.WaitsAgainAt != null);

    private static readonly Func<ReviewFlag, bool> AreOpen = Open.Compile();
    private static readonly Func<ReviewFlag, bool> AreWaiting = Waiting.Compile();

    private ReviewFlag()
    {
    }

    public Guid Id { get; private set; }
    public Guid ObjectiveId { get; private set; }
    public ReviewFlagKind Kind { get; private set; }
    public DateTimeOffset RaisedAt { get; private set; }

    /// <summary>When its rule no longer held.</summary>
    public DateTimeOffset? ClearedAt { get; private set; }

    /// <summary>The last answer; null while there is none. The history of the IEP keeps those before it.</summary>
    public DateTimeOffset? AnsweredAt { get; private set; }
    public Guid? AnsweredBy { get; private set; }

    /// <summary>What will be tried. Null when the answer was another target or mastery rule.</summary>
    [AuditIgnore]
    public string? AnswerNote { get; private set; }

    /// <summary>Since when the rule holds once more for what came since the answer. Null while it does not.</summary>
    public DateTimeOffset? WaitsAgainAt { get; private set; }

    public DateTimeOffset? DismissedAt { get; private set; }
    public Guid? DismissedBy { get; private set; }

    [AuditIgnore]
    public string? DismissNote { get; private set; }

    public bool IsOpen => AreOpen(this);

    public bool IsWaiting => AreWaiting(this);

    /// <summary>Since when somebody has to do something about it.</summary>
    public DateTimeOffset WaitsSince => WaitsAgainAt ?? RaisedAt;

    /// <summary>What the rule makes of the flags of one objective now: it raises one, or the open one clears, or waits again after its answer, or no
    /// longer does. After an answer or a dismissal it counts from that, also when the flag cleared since.</summary>
    /// <param name="own">Every flag that the objective had by this rule.</param>
    /// <param name="holdsSince">Whether the rule holds for what came since a moment; null for since the beginning.</param>
    /// <returns>The flag that is another now, or a new one. Null when nothing changed.</returns>
    public static ReviewFlag? Follow(
        Guid objectiveId, ReviewFlagKind kind, IReadOnlyCollection<ReviewFlag> own, Func<DateTimeOffset?, bool> holdsSince, DateTimeOffset now)
    {
        ReviewFlag? open = own.SingleOrDefault(f => f.IsOpen);
        bool holds = holdsSince(own.Where(f => f != open).Max(f => f.DismissedAt ?? f.AnsweredAt));
        if (open is null)
        {
            return holds ? new() { Id = Guid.CreateVersion7(), ObjectiveId = objectiveId, Kind = kind, RaisedAt = now } : null;
        }

        if (!holds)
        {
            open.ClearedAt = now;
            return open;
        }

        if (open.AnsweredAt is not { } answeredAt || holdsSince(answeredAt) == open.IsWaiting)
        {
            return null;
        }

        open.WaitsAgainAt = open.IsWaiting ? null : now;
        return open;
    }

    /// <param name="note">Null when the target or the mastery rule was changed.</param>
    public IReadOnlyList<IepChange> Answer(IepObjective objective, string? note, Guid by, DateTimeOffset now)
    {
        (AnsweredAt, AnsweredBy, AnswerNote, WaitsAgainAt) = (now, by, note, null);
        return Said(objective, note);
    }

    public IReadOnlyList<IepChange> Dismiss(IepObjective objective, string note, Guid by, DateTimeOffset now)
    {
        (DismissedAt, DismissedBy, DismissNote) = (now, by, note);
        return Said(objective, note);
    }

    private IReadOnlyList<IepChange> Said(IepObjective objective, string? note)
    {
        IepChange which = objective.ChangeOf("reviewFlag", null, IepValue.Of(Kind.ToString()));
        return note is null ? [which] : [which, objective.ChangeOf("note", null, IepValue.Of(note))];
    }
}
