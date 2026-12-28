namespace Iep.Domain.Reports;

/// <summary>Stored and sent by name.</summary>
internal enum ReportStatus
{
    /// <summary>A Supervisor made it and has not decided. What it says is worked out each time somebody reads it.</summary>
    Draft,

    /// <summary>A Supervisor decided that it does not go out, with a reason. Final.</summary>
    Discarded,

    /// <summary>The guardians read it. What it says is stored, and does not change any more.</summary>
    Published,
}

/// <summary>The days that a report is about, both included.</summary>
internal sealed record ReportPeriod(DateOnly FirstDay, DateOnly LastDay)
{
    /// <param name="day">Null when it has none.</param>
    public bool Holds(DateOnly? day) => day >= FirstDay && day <= LastDay;
}

/// <summary>A Progress report (glossary) of one IEP. It is never deleted. Not audited: the history of the IEP has a line for each act, for those who read a
/// Draft of a report. The audit log has other readers.</summary>
internal sealed class ProgressReport
{
    private readonly List<ReportComment> comments = [];
    private readonly List<ReportNote> notes = [];

    private ProgressReport()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public DateOnly FirstDay { get; private set; }
    public DateOnly LastDay { get; private set; }
    public ReportStatus Status { get; private set; }

    /// <summary>The Supervisor's message to the guardians, as written; null while there is none.</summary>
    public string? OverallComment { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The last time that a text was written. It moves the version also when the text has a row of its own.</summary>
    public DateTimeOffset? ChangedAt { get; private set; }

    /// <summary>JSON of a <see cref="ReportSnapshot"/>, from the publishing on.</summary>
    public string? Snapshot { get; private set; }
    public Guid? PublishedBy { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    public string? DiscardReason { get; private set; }
    public Guid? DiscardedBy { get; private set; }
    public DateTimeOffset? DiscardedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    /// <summary>The Supervisor's, for the guardians.</summary>
    public IReadOnlyList<ReportComment> Comments => comments;

    /// <summary>For the Supervisor. No guardian ever reads one.</summary>
    public IReadOnlyList<ReportNote> Notes => notes;

    public ReportPeriod Period => new(FirstDay, LastDay);

    public static ProgressReport Of(Guid iepId, ReportPeriod period, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        FirstDay = period.FirstDay,
        LastDay = period.LastDay,
        Status = ReportStatus.Draft,
        CreatedBy = by,
        CreatedAt = now,
    };

    /// <summary>The overall comment.</summary>
    /// <param name="text">Null for none, as for the two after it.</param>
    public void Comment(string? text, DateTimeOffset now) => (OverallComment, ChangedAt) = (text, now);

    public void CommentOn(Guid objectiveId, string? text, Guid by, DateTimeOffset now) => Write(comments, objectiveId, text, by, now);

    public void NoteOn(Guid objectiveId, string? text, Guid by, DateTimeOffset now) => Write(notes, objectiveId, text, by, now);

    public void Publish(ReportSnapshot snapshot, Guid by, DateTimeOffset now) =>
        (Status, Snapshot, PublishedBy, PublishedAt) = (ReportStatus.Published, snapshot.ToJson(), by, now);

    public void Discard(string reason, Guid by, DateTimeOffset now) =>
        (Status, DiscardReason, DiscardedBy, DiscardedAt) = (ReportStatus.Discarded, reason, by, now);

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
