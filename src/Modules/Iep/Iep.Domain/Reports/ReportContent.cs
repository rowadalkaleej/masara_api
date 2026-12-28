using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;

namespace Iep.Domain.Reports;

/// <summary>Where a report shows a skill, which is what the guardians call an objective. Stored and sent by name.</summary>
internal enum SkillStatus
{
    NotStarted,

    /// <summary>Also one whose mastery rule is met: only the staff knows of that.</summary>
    InProgress,
    Mastered,
    Stopped,
}

/// <summary>Stored and sent by name.</summary>
internal enum ReportChangeKind
{
    TargetChanged,
    Mastered,
    Reopened,
    Stopped,
}

/// <summary>What a follow-up check in the period says. Stored and sent by name.</summary>
internal enum ReportCheck
{
    Holding,

    /// <summary>The skill was reopened after it.</summary>
    WorkedOnAgain,
}

/// <param name="Gender">As Students has it; null when nobody knows it.</param>
internal sealed record ReportStudent(string NameAr, string? NameEn, string? Gender);

internal sealed record ReportPerson(string Name, string? NameEn);

/// <param name="MasteredInPeriod">The skills that were mastered in the period, and still were at its end.</param>
/// <param name="WorkingOn">The skills in progress at its end.</param>
internal sealed record ReportHeadline(int MasteredInPeriod, int WorkingOn);

/// <param name="On">Null when nobody knows the day of a baseline.</param>
internal sealed record ReportResult(decimal Value, DateOnly? On);

/// <summary>Something that happened to a skill in the period.</summary>
/// <param name="From">Only of a target, like <paramref name="To"/>.</param>
/// <param name="Reason">As it was written; null when there is none.</param>
internal sealed record ReportChange(ReportChangeKind Kind, DateOnly On, decimal? From, decimal? To, string? Reason);

/// <summary>The numbers of a skill that was begun, as they stood at the end of the period.</summary>
/// <param name="Start">The last result that counts from before the period, else the first one in it, else the baseline. In a Final report
/// the baseline.</param>
/// <param name="Points">Every result up to the end of the period, by day.</param>
internal sealed record ReportProgress(
    ProgressWord Word, int? Steps, MeasurementType MeasurementType, BilingualText? Unit, string Direction, ReportResult? Start, ReportResult? Now, decimal? Target,
    ReportResult? Baseline, IReadOnlyList<ReportResult> Points, ReportCheck? Check);

/// <param name="ObjectiveId">For the staff. It is not sent to a guardian.</param>
/// <param name="Changes">Null when the progress is hidden, like <paramref name="Progress"/>, which is also null of a skill that was not begun or was stopped.</param>
/// <param name="Comment">The Supervisor's.</param>
/// <param name="CarriesOver">Of a Final report: whether the next IEP goes on with it. Null when nobody knows, and in every other report.</param>
internal sealed record ReportSkill(
    Guid ObjectiveId, BilingualText Name, SkillStatus Status, IReadOnlyList<ReportChange>? Changes, ReportProgress? Progress, string? Comment,
    bool? CarriesOver = null);

/// <summary>Something to do at home.</summary>
internal sealed record ReportActivity(BilingualText Skill, BilingualText Instruction);

internal sealed record ReportReasonCount(NotHeldReason Reason, int Count);

/// <summary>A session, as far as the sessions line needs it.</summary>
/// <param name="MarkedOn">The day in the branch on which somebody said that it was not held, or on which the IEP ended.</param>
internal sealed record SessionOfReport(SessionStatus Status, DateOnly? HeldDate, DateOnly? PlannedDate, NotHeldReason? NotHeldReason, DateOnly? MarkedOn);

/// <summary>The sessions line: what became of the sessions of the period. The four numbers add up to <see cref="Total"/>.</summary>
/// <param name="Reasons">Of those that were not held, the most frequent first.</param>
/// <param name="BeingCompleted">Drafts and Incomplete ones, also when the end of the IEP left them unfinished.</param>
/// <param name="NotRecorded">Planned in the period, and nobody said what became of them.</param>
internal sealed record ReportSessions(int Held, int NotHeld, IReadOnlyList<ReportReasonCount> Reasons, int BeingCompleted, int NotRecorded)
{
    [JsonIgnore]
    public int Total => Held + NotHeld + BeingCompleted + NotRecorded;

    /// <summary>The end of the IEP marks every Planned session Not held. One that was due by that day is still one that nobody recorded. A later one, or one without
    /// a day, was never to be held and is in none of the numbers.</summary>
    public static ReportSessions Of(ReportPeriod period, IEnumerable<SessionOfReport> sessions)
    {
        SessionOfReport[] inPeriod =
        [
            .. sessions.Where(s => s.NotHeldReason != NotHeldReason.IepEnded || s.PlannedDate <= s.MarkedOn)
                .Select(s => s.NotHeldReason == NotHeldReason.IepEnded ? s with { Status = SessionStatus.Planned } : s)
                .Where(s => period.Holds(s.Status switch
            {
                SessionStatus.Planned => s.PlannedDate,
                SessionStatus.NotHeld => s.PlannedDate ?? s.MarkedOn,

                // One that was signed as Incomplete can lack its held date.
                _ => s.HeldDate ?? s.PlannedDate,
            })),
        ];
        NotHeldReason[] notHeld = [.. inPeriod.Where(s => s.Status == SessionStatus.NotHeld).Select(s => s.NotHeldReason!.Value)];
        return new ReportSessions(
            inPeriod.Count(s => s.Status == SessionStatus.Complete), notHeld.Length,
            [.. notHeld.GroupBy(r => r).Select(g => new ReportReasonCount(g.Key, g.Count())).OrderByDescending(r => r.Count).ThenBy(r => r.Reason)],
            inPeriod.Count(s => s.Status is SessionStatus.Draft or SessionStatus.Incomplete), inPeriod.Count(s => s.Status == SessionStatus.Planned));
    }
}

/// <summary>All that the guardians read of a report, but for who published it. What a Supervisor hides on the IEP is null in it.</summary>
/// <param name="Message">The Supervisor's overall comment; null while nobody wrote it.</param>
/// <param name="Skills">In the order of the IEP.</param>
internal sealed record ReportContent(
    ReportPeriod Period, ReportStudent Student, ReportHeadline? Headline, string? Message, IReadOnlyList<ReportSkill>? Skills,
    IReadOnlyList<ReportActivity>? AtHome, ReportSessions? Sessions)
{
    /// <summary>It is another one as soon as anything in the content is. With it a Supervisor publishes what they read.</summary>
    public string Fingerprint() => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, ReportSnapshot.Json))));
}

/// <summary>An objective that a report is about, for the staff: they read and write on it also when the guardians are shown no skills.</summary>
internal sealed record ReportObjective(Guid ObjectiveId, BilingualText Performance, SkillStatus Status);

/// <summary>What is stored of a published report, which is shown from this alone. A later shape has to read the earlier ones.</summary>
/// <param name="Format">Which shape it is.</param>
/// <param name="Supervisor">Who published it.</param>
/// <param name="Objectives">In the order of the IEP. Not for the guardians.</param>
internal sealed record ReportSnapshot(int Format, ReportContent Content, ReportPerson Supervisor, IReadOnlyList<ReportObjective> Objectives)
{
    private const int CurrentFormat = 1;

    /// <summary>The enums stand by name, as in the columns.</summary>
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static ReportSnapshot Of(ReportContent content, ReportPerson supervisor, IReadOnlyList<ReportObjective> objectives) =>
        new(CurrentFormat, content, supervisor, objectives);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static ReportSnapshot Read(string json) => JsonSerializer.Deserialize<ReportSnapshot>(json, Json)!;
}
