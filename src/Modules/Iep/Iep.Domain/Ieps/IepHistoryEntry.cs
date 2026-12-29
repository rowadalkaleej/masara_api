using System.Globalization;
using System.Text.Json;

namespace Iep.Domain.Ieps;

/// <summary>What was done. Stored by name.</summary>
internal enum IepHistoryKind
{
    /// <summary>The Draft was made: a Supervisor approved the diagnosis, or had it made. With the IEP before it, and what did not come
    /// along.</summary>
    Created,
    AgeRangeChosen,

    /// <summary>With the settings that the new template changed.</summary>
    TemplateSwitched,

    /// <summary>A Supervisor pressed start on the first screen.</summary>
    SetUp,
    SettingsChanged,
    PresentLevelChanged,
    FamilyPrioritiesChanged,
    StudentViewsChanged,
    PresentLevelAdded,
    ObjectiveAdded,
    ObjectiveChanged,
    ResponsibleChanged,

    /// <summary>With the reason, like the one after it.</summary>
    BaselineCorrected,
    ObjectiveStopped,
    PendingObjectiveWritten,

    /// <summary>Its wording was changed, or it was sent again after a rejection.</summary>
    PendingObjectiveChanged,
    PendingObjectiveApproved,

    /// <summary>With the reason, or with its code when the system did it.</summary>
    PendingObjectiveRejected,

    /// <summary>Taken off a Draft, or a Pending objective that was withdrawn.</summary>
    ObjectiveRemoved,
    SessionServiceAdded,
    SessionServiceChanged,
    SessionServiceEnded,

    /// <summary>Taken off a Draft, with all that it said.</summary>
    SessionServiceRemoved,

    /// <summary>With the objectives that somebody took over at the same time.</summary>
    ServiceProviderChanged,

    /// <summary>A Supervisor added it, or approved the suggestion.</summary>
    SupportServiceAdded,
    SupportServiceChanged,
    SupportServiceEnded,
    SupportServiceRemoved,
    StaffMedicalNoteChanged,

    /// <summary>Says only that they changed: not every reader of the history may read them.</summary>
    MedicationsChanged,

    /// <summary>A Supervisor added it, or approved the suggestion.</summary>
    AccommodationAdded,
    AccommodationChanged,
    AccommodationRemoved,
    PlacementChosen,
    SessionFormAdded,
    SessionFormRemoved,

    /// <summary>Also when it takes the place of another file.</summary>
    ClassTimetableAttached,

    /// <summary>A Supervisor added a hidden optional section.</summary>
    SectionAdded,

    /// <summary>It is hidden again.</summary>
    SectionRemoved,
    BehaviourAdded,
    BehaviourChanged,
    BehaviourRemoved,

    /// <summary>Also when it is started.</summary>
    TransitionPlanChanged,

    /// <summary>With its actions.</summary>
    TransitionPlanRemoved,
    TransitionActionAdded,

    /// <summary>Also when it is ticked as done.</summary>
    TransitionActionChanged,
    TransitionActionRemoved,

    /// <summary>How the school contacts the family, and the guidance.</summary>
    FamilyRoleChanged,
    FamilyPracticeAdded,
    FamilyPracticeChanged,
    FamilyPracticeRemoved,
    ConsultationAdded,
    ConsultationChanged,
    ConsultationRemoved,

    /// <summary>The Draft became Active, with its dates and what the guardians see.</summary>
    Activated,

    /// <summary>A Supervisor changed what the guardians see of an IEP, or whether they see a Cancelled one.</summary>
    GuardianViewChanged,

    /// <summary>Also when it is corrected.</summary>
    TeamMeetingRecorded,

    /// <summary>Also when it takes the place of another file.</summary>
    MeetingCopyAttached,

    /// <summary>With the decision for each goal.</summary>
    ReviewRecorded,
    ReviewCorrected,

    /// <summary>With all that it said, the views included.</summary>
    ReviewRemoved,

    /// <summary>A care team member added their view, or changed it.</summary>
    ReviewViewWritten,

    /// <summary>Also when it takes the place of another file.</summary>
    ReviewFileAttached,

    /// <summary>A Supervisor moved the end date of an Active IEP to a later day.</summary>
    EndDateChanged,

    /// <summary>With how: by a Supervisor, by itself, or because the next one was activated. And with how many Planned sessions it took.</summary>
    Completed,

    /// <summary>With the reason, and the same number.</summary>
    Cancelled,

    /// <summary>A Supervisor chose which objectives of the earlier IEP go on. Without changes when they chose none.</summary>
    ObjectivesCarriedOver,

    /// <summary>An IEP that ended is Active again, with the reason, the new end date and how it had ended.</summary>
    Reopened,

    /// <summary>A Supervisor added a session to a service, beyond its total.</summary>
    ExtraSessionAdded,

    /// <summary>The Planned date of one session was set, changed or cleared, or the approval of a Class Schedule set those of several.</summary>
    PlannedDateChanged,

    /// <summary>A session became a Draft. None of these five says what was recorded.</summary>
    SessionStarted,

    /// <summary>It is Planned again.</summary>
    SessionStartUndone,

    /// <summary>Somebody else than before saved the record.</summary>
    SessionRecorded,

    /// <summary>With what it became: Complete or Incomplete.</summary>
    SessionSigned,

    /// <summary>One that was signed as Incomplete is Complete.</summary>
    SessionCompleted,

    /// <summary>With the reason. Those that the end of the IEP took have no line of their own.</summary>
    SessionNotHeld,

    /// <summary>One that was Not held is Planned again.</summary>
    SessionSetBack,

    /// <summary>A Supervisor set, changed or took off who holds a session in place of its provider.</summary>
    SubstituteChanged,

    /// <summary>Somebody proposed a change of a Complete session. None of these four says what was recorded.</summary>
    SessionChangeProposed,
    SessionChangeAccepted,

    /// <summary>With the reason, or with its code when the system did it.</summary>
    SessionChangeRejected,

    /// <summary>A Supervisor changed a Complete session.</summary>
    SessionChangeApplied,

    /// <summary>A Supervisor hid one session from the guardians, or shows it again.</summary>
    SessionGuardianViewChanged,

    /// <summary>With the day of the follow-up check when there is to be one, and the reason when somebody gave one.</summary>
    ObjectiveMastered,

    /// <summary>A Mastered objective is worked on again.</summary>
    ObjectiveReopened,

    /// <summary>A Supervisor made a Draft of a progress report. Which of these lines are only for who reads such a Draft is in
    /// <see cref="IepHistoryEntry.OfDraftReports"/>.</summary>
    ReportCreated,

    /// <summary>The Supervisor's comment for the guardians, on the whole or on one objective.</summary>
    ReportCommentChanged,

    /// <summary>The internal note on one objective.</summary>
    ReportNoteChanged,

    /// <summary>With the reason.</summary>
    ReportDiscarded,
    ReportPublished,

    /// <summary>By a guardian, for the first time.</summary>
    ReportOpened,

    /// <summary>The system made a Draft: at the end of a term, or when the IEP was Completed.</summary>
    ReportPrepared,

    /// <summary>A Supervisor made a Draft that follows a published report.</summary>
    ReportNewVersion,

    /// <summary>With the reason.</summary>
    ReportWithdrawn,

    /// <summary>With the code of the reason.</summary>
    ReportDiscardedBySystem,

    /// <summary>A Supervisor requires a file in one session. Each of these six has the kind of the file, and none its name.</summary>
    SessionFileRequired,
    SessionFileNoLongerRequired,

    /// <summary>From a signed session, with the reason. What goes before the signature has no line: a Draft is for few.</summary>
    SessionFileRemovalProposed,

    /// <summary>By the Supervisor who removed it, or who accepted that. With the reason.</summary>
    SessionFileRemoved,

    /// <summary>With the reason, or with its code when the system did it.</summary>
    SessionFileRemovalRejected,

    /// <summary>A Supervisor shows a file to the guardians, or hides it again.</summary>
    SessionFileGuardianViewChanged,

    /// <summary>Somebody wrote what will be tried for an objective that needs review. An answer by another target or mastery rule is an
    /// <see cref="ObjectiveChanged"/> that names the flag.</summary>
    ReviewFlagAnswered,

    /// <summary>With the note.</summary>
    ReviewFlagDismissed,
}

/// <summary>One value that changed; null for none.</summary>
/// <param name="Field">A name that the screens translate.</param>
/// <param name="Of">What the field belongs to when an IEP has it more than once: the domain of a present level, the performance of an
/// objective, a service, an accommodation, an entry of an optional section, or a review. A goal and an author within a review have its date with
/// them.</param>
internal sealed record IepChange(string Field, IepValue? Before, IepValue? After, IepValue? Of = null);

/// <summary>A text in both languages, or a <paramref name="Value"/> that is the same in both: a number, a date or a value of a
/// list.</summary>
internal sealed record IepValue(string? Value, string? Ar, string? En)
{
    public static IepValue Of(PickedEntry entry) => new(null, entry.NameAr, entry.NameEn);

    public static IepValue? Of(string? value) => value is null ? null : new IepValue(value, null, null);

    /// <summary>The names, a line for each; null without entries.</summary>
    public static IepValue? NamesOf(IEnumerable<PickedEntry> entries)
    {
        PickedEntry[] named = [.. entries];
        return named.Length == 0 ? null : new IepValue(null, string.Join('\n', named.Select(e => e.NameAr)), string.Join('\n', named.Select(e => e.NameEn)));
    }

    /// <summary>Without the zeros that a number has after its last decimal.</summary>
    public static IepValue? Of(decimal? value) => Of(value?.ToString("0.############", CultureInfo.InvariantCulture));

    public static IepValue? Of(DateOnly? value) => Of(value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    public static IepValue? Of(BilingualText text) => text is { Ar: null, En: null } ? null : new IepValue(null, text.Ar, text.En);
}

/// <summary>A line of the history of an IEP, for its readers. It never changes. The audit log stands beside it.</summary>
internal sealed class IepHistoryEntry
{
    /// <summary>What is only for who reads a Draft of a progress report: that there is or was one, and the line of a
    /// withdrawal. The report itself gives the reason of its withdrawal to everybody who may read it.</summary>
    public static readonly IReadOnlyList<IepHistoryKind> OfDraftReports =
    [
        IepHistoryKind.ReportCreated, IepHistoryKind.ReportCommentChanged, IepHistoryKind.ReportNoteChanged, IepHistoryKind.ReportDiscarded,
        IepHistoryKind.ReportPrepared, IepHistoryKind.ReportNewVersion, IepHistoryKind.ReportWithdrawn, IepHistoryKind.ReportDiscardedBySystem,
    ];

    private IepHistoryEntry()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public IepHistoryKind Kind { get; private set; }

    /// <summary>The person who really acted; null when the system did.</summary>
    public Guid? DoneBy { get; private set; }
    public DateTimeOffset DoneAt { get; private set; }

    /// <summary>JSON array of <see cref="IepChange"/>.</summary>
    public string Changes { get; private set; } = "[]";

    /// <summary>The session that was a Draft when this was done in it, when the line says something of what is in it. Until that is signed the line is only for who
    /// reads the Draft.</summary>
    public Guid? DraftSessionId { get; private set; }

    public static IepHistoryEntry Of(
        Guid iepId, IepHistoryKind kind, IReadOnlyList<IepChange> changes, Guid? by, DateTimeOffset now, Guid? draftSessionId = null) => new()
    {
        DraftSessionId = draftSessionId,
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        Kind = kind,
        DoneBy = by,
        DoneAt = now,
        Changes = JsonSerializer.Serialize(changes, JsonSerializerOptions.Web),
    };

    public IReadOnlyList<IepChange> ReadChanges() => JsonSerializer.Deserialize<IepChange[]>(Changes, JsonSerializerOptions.Web)!;
}
