using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using SharedKernel;

namespace Iep.Domain.Reports;

/// <summary>Stored and sent by name.</summary>
internal enum ReportStatus
{
    /// <summary>Nobody has decided on it. What it says is worked out each time somebody reads it.</summary>
    Draft,

    /// <summary>It does not go out: a Supervisor decided so, with a reason, or the system, with a code. Final.</summary>
    Discarded,

    /// <summary>The guardians read it. What it says is stored, and does not change any more, whatever comes after this.</summary>
    Published,

    /// <summary>A newer version was published. Final.</summary>
    Replaced,

    /// <summary>A Supervisor took it back, with a reason. Final.</summary>
    Withdrawn,
}

/// <summary>Stored and sent by name.</summary>
internal enum ReportKind
{
    /// <summary>A Supervisor chose the period.</summary>
    OnDemand,

    /// <summary>The system prepared it at the end of a term.</summary>
    Term,

    /// <summary>The system prepared it when the IEP was Completed. It is about the whole IEP.</summary>
    Final,
}

/// <summary>Why the system, and no person, discarded a Draft. Stored and sent by name, for the screens to put into words.</summary>
internal enum ReportDiscardCode
{
    IepReopened,

    /// <summary>The version that it follows.</summary>
    ReportWithdrawn,
}

/// <summary>The days that a report is about, both included.</summary>
internal sealed record ReportPeriod(DateOnly FirstDay, DateOnly LastDay)
{
    /// <param name="day">Null when it has none.</param>
    public bool Holds(DateOnly? day) => day >= FirstDay && day <= LastDay;

    /// <summary>Whether a change of a Complete session changes what a report of these days is made of: a result that counts, or the day. Not a note, the help or
    /// the minutes, which no report has.</summary>
    public bool IsChangedBy(KeptRecord before, KeptRecord after)
    {
        (DateOnly? from, DateOnly? to) = (before.Details.HeldDate, after.Details.HeldDate);
        return (Holds(from) || Holds(to)) && (from != to || !CountedOf(before).SetEquals(CountedOf(after)));

        static HashSet<(Guid, int?, decimal?, int?, int?, int?)> CountedOf(KeptRecord record) =>
            [.. record.Results.Select(r => (r.ObjectiveId, r.Value.Score, r.Value.Quantity, r.Value.Correct, r.Value.Attempts, r.CheckOfMastery))];
    }
}

/// <summary>A term as it was when its report was prepared.</summary>
internal sealed record PickedTerm(Guid Id, BilingualText Name, BilingualText AcademicYear);

/// <summary>A Progress report (glossary) of one IEP, in one version. The versions of a report are a line: each but the first follows another, and all name the
/// first one as their root. It is never deleted. Not audited: the history of the IEP has a line for each act, for those who read a Draft of a report. The
/// audit log has other readers.</summary>
internal sealed class ProgressReport
{
    private readonly List<ReportComment> comments = [];
    private readonly List<ReportNote> notes = [];

    private ProgressReport()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public ReportKind Kind { get; private set; }

    // Only of a Term report, all five.
    public Guid? TermId { get; private set; }
    public string? TermNameAr { get; private set; }
    public string? TermNameEn { get; private set; }
    public string? TermYearAr { get; private set; }
    public string? TermYearEn { get; private set; }
    public DateOnly FirstDay { get; private set; }
    public DateOnly LastDay { get; private set; }

    /// <summary>The first version of the line: itself when it is that one.</summary>
    public Guid RootId { get; private set; }

    /// <summary>The version before it; null for the first.</summary>
    public Guid? FollowsId { get; private set; }

    /// <summary>From 1. One that follows a version has the next number, also after another Draft that did was discarded.</summary>
    public int VersionNumber { get; private set; }
    public ReportStatus Status { get; private set; }

    /// <summary>The conversation in which a guardian asked for it. Null for none, and for each version after the first.</summary>
    public Guid? ReportRequestId { get; private set; }

    /// <summary>The Supervisor's message to the guardians, as written; null while there is none.</summary>
    public string? OverallComment { get; private set; }

    /// <summary>Null when the system prepared it.</summary>
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The last time that a text was written. It moves the version also when the text has a row of its own.</summary>
    public DateTimeOffset? ChangedAt { get; private set; }

    /// <summary>JSON of a <see cref="ReportSnapshot"/>, from the publishing on.</summary>
    public string? Snapshot { get; private set; }
    public Guid? PublishedBy { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>When a newer version was published.</summary>
    public DateTimeOffset? ReplacedAt { get; private set; }

    public string? WithdrawReason { get; private set; }
    public Guid? WithdrawnBy { get; private set; }
    public DateTimeOffset? WithdrawnAt { get; private set; }

    public string? DiscardReason { get; private set; }

    /// <summary>In place of the reason, when the system discarded it. Then nobody did.</summary>
    public ReportDiscardCode? DiscardCode { get; private set; }
    public Guid? DiscardedBy { get; private set; }
    public DateTimeOffset? DiscardedAt { get; private set; }

    /// <summary>When its IEP was reopened after a Final report was published: it tells of an end that did not hold. Null for every other one.</summary>
    public DateTimeOffset? IepReopenedAt { get; private set; }

    /// <summary>Why, for the staff.</summary>
    public string? IepReopeningReason { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    /// <summary>The Supervisor's, for the guardians.</summary>
    public IReadOnlyList<ReportComment> Comments => comments;

    /// <summary>For the Supervisor. No guardian ever reads one.</summary>
    public IReadOnlyList<ReportNote> Notes => notes;

    public ReportPeriod Period => new(FirstDay, LastDay);

    /// <summary>Null unless it is a Term report.</summary>
    public PickedTerm? Term => TermId is { } id ? new(id, new(TermNameAr, TermNameEn), new(TermYearAr, TermYearEn)) : null;

    /// <param name="by">Null when the system prepares it.</param>
    /// <param name="follows">The version before it; null for the first one.</param>
    /// <param name="reportRequestId">The request that it is to answer.</param>
    public static ProgressReport Of(
        Guid iepId, ReportKind kind, PickedTerm? term, ReportPeriod period, Guid? by, DateTimeOffset now, ProgressReport? follows = null,
        Guid? reportRequestId = null)
    {
        var id = Guid.CreateVersion7();
        return new()
        {
            Id = id,
            IepId = iepId,
            Kind = kind,
            TermId = term?.Id,
            TermNameAr = term?.Name.Ar,
            TermNameEn = term?.Name.En,
            TermYearAr = term?.AcademicYear.Ar,
            TermYearEn = term?.AcademicYear.En,
            FirstDay = period.FirstDay,
            LastDay = period.LastDay,
            RootId = follows?.RootId ?? id,
            FollowsId = follows?.Id,
            VersionNumber = (follows?.VersionNumber ?? 0) + 1,
            Status = ReportStatus.Draft,
            ReportRequestId = reportRequestId,
            CreatedBy = by,
            CreatedAt = now,
        };
    }

    /// <summary>Why nobody makes the next version by hand; null when a Supervisor can.</summary>
    /// <param name="draftId">Of the Draft that follows this one already; null for none.</param>
    /// <param name="iep">The status of its IEP.</param>
    public Error? NextVersionRefusal(Guid? draftId, IepStatus iep) => Status != ReportStatus.Published ? IepErrors.ReportNotLatestPublished
        : IepReopenedAt is not null && iep == IepStatus.Active ? IepErrors.ReportIepReopened
        : draftId is { } draft ? IepErrors.ReportNewVersionExists(draft)
        : iep is not (IepStatus.Active or IepStatus.Completed) ? IepErrors.ReportOnActiveOrCompletedOnly
        : null;

    /// <summary>Whether another Final report is on its way to take the place of this one, from before the IEP was reopened: it is prepared when the IEP ends, or
    /// waits as a Draft.</summary>
    /// <param name="draftId">As for <see cref="NextVersionRefusal"/>, like <paramref name="iep"/>.</param>
    public bool AwaitsNewFinal(Guid? draftId, IepStatus iep) => Status == ReportStatus.Published && IepReopenedAt is not null
        && (iep == IepStatus.Active || iep == IepStatus.Completed && draftId is not null);

    /// <summary>A Draft of the next version of a published one, with the comments that this has for the guardians. The internal notes stay behind.</summary>
    public ProgressReport NextVersion(Guid by, DateTimeOffset now)
    {
        ProgressReport next = Of(IepId, Kind, Term, Period, by, now, this);
        next.OverallComment = OverallComment;
        foreach (ReportComment comment in comments.Where(c => c.Text is not null))
        {
            next.CommentOn(comment.ObjectiveId, comment.Text, comment.WrittenBy, comment.WrittenAt);
        }

        next.ChangedAt = null;
        return next;
    }

    /// <summary>The published version that this Draft follows is withdrawn, and tells of another end of the IEP. So this one is no newer version of it: it is a
    /// report of its own.</summary>
    public void StandAlone() => (RootId, FollowsId, VersionNumber) = (Id, null, 1);

    /// <summary>The overall comment.</summary>
    /// <param name="text">Null for none, as for the two after it.</param>
    public void Comment(string? text, DateTimeOffset now) => (OverallComment, ChangedAt) = (text, now);

    public void CommentOn(Guid objectiveId, string? text, Guid by, DateTimeOffset now) => Write(comments, objectiveId, text, by, now);

    public void NoteOn(Guid objectiveId, string? text, Guid by, DateTimeOffset now) => Write(notes, objectiveId, text, by, now);

    public void Publish(ReportSnapshot snapshot, Guid by, DateTimeOffset now) =>
        (Status, Snapshot, PublishedBy, PublishedAt) = (ReportStatus.Published, snapshot.ToJson(), by, now);

    /// <summary>A newer version of the published one goes out.</summary>
    public void Replace(DateTimeOffset now) => (Status, ReplacedAt) = (ReportStatus.Replaced, now);

    public void Withdraw(string reason, Guid by, DateTimeOffset now) =>
        (Status, WithdrawReason, WithdrawnBy, WithdrawnAt) = (ReportStatus.Withdrawn, reason, by, now);

    public void Discard(string reason, Guid by, DateTimeOffset now) =>
        (Status, DiscardReason, DiscardedBy, DiscardedAt) = (ReportStatus.Discarded, reason, by, now);

    /// <summary>By the system.</summary>
    public void Discard(ReportDiscardCode code, DateTimeOffset now) => (Status, DiscardCode, DiscardedAt) = (ReportStatus.Discarded, code, now);

    /// <summary>The IEP of the published Final report runs again.</summary>
    public void MarkIepReopened(string reason, DateTimeOffset now) => (IepReopenedAt, IepReopeningReason) = (now, reason);

    /// <summary>A text that is emptied keeps its row, with who did it.</summary>
    private void Write<T>(List<T> texts, Guid objectiveId, string? text, Guid by, DateTimeOffset now)
        where T : ReportText, new()
    {
        if (texts.Find(t => t.ObjectiveId == objectiveId) is not { } row)
        {
            row = new T();
            row.About(Id, objectiveId);
            texts.Add(row);
        }

        row.Write(text, by, now);
        ChangedAt = now;
    }
}

/// <summary>What somebody wrote about one objective in a report. A report has one of a kind for each.</summary>
internal abstract class ReportText
{
    public Guid ReportId { get; private set; }
    public Guid ObjectiveId { get; private set; }

    /// <summary>Null once it was emptied.</summary>
    public string? Text { get; private set; }

    /// <summary>The last one who wrote it.</summary>
    public Guid WrittenBy { get; private set; }
    public DateTimeOffset WrittenAt { get; private set; }

    /// <summary>Fills in a new row.</summary>
    public void About(Guid reportId, Guid objectiveId) => (ReportId, ObjectiveId) = (reportId, objectiveId);

    public void Write(string? text, Guid by, DateTimeOffset now) => (Text, WrittenBy, WrittenAt) = (text, by, now);
}

/// <summary>The Supervisor's comment on an objective, for the guardians.</summary>
internal sealed class ReportComment : ReportText;

/// <summary>An internal note on an objective, for the Supervisor.</summary>
internal sealed class ReportNote : ReportText;

/// <summary>The first time that a guardian opened a published report. One for each guardian; later openings are not kept.</summary>
internal sealed class ReportOpening
{
    private ReportOpening()
    {
    }

    public Guid ReportId { get; private set; }
    public Guid GuardianId { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }

    public static ReportOpening Of(Guid reportId, Guid guardianId, DateTimeOffset now) => new() { ReportId = reportId, GuardianId = guardianId, OpenedAt = now };
}
