using Iep.Domain.Sessions;
using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>Stored by name; the names are those of the catalog.</summary>
internal enum MeasurementType
{
    /// <summary>0 to 10, as in the diagnosis.</summary>
    Rating,
    Quantity,
    PercentCorrect,
}

/// <summary>Of an objective of an Active IEP. On a Draft it says nothing yet. Stored by name. The audit log shows the numbers, so a new one goes
/// last.</summary>
internal enum IepObjectiveStatus
{
    /// <summary>No Complete session has a result of it.</summary>
    NotStarted,

    /// <summary>A Supervisor confirmed it. Read only, but for its target and its mastery rule.</summary>
    Mastered,

    /// <summary>A Supervisor ended it before it was mastered. Read only.</summary>
    Stopped,

    /// <summary>It has results, and its mastery rule is not met.</summary>
    InProgress,

    /// <summary>Its mastery rule is met, and it waits for a Supervisor to confirm it. It is still worked on.</summary>
    RuleMet,
}

/// <summary>What the sessions say about the mastery rule of a Mastered objective, which stays Mastered whatever they say. Stored by name. The audit log shows
/// the numbers, so a new one goes last.</summary>
internal enum MasteryRuleState
{
    /// <summary>It was not met when a Supervisor marked the objective as Mastered, nor since.</summary>
    NotMet,
    Met,

    /// <summary>It was met, and is not any more: by a late entry, a changed session, or another target or rule.</summary>
    NoLongerMet,
}

/// <summary>What the sessions changed about an objective that somebody is told of.</summary>
/// <param name="Rule">Its mastery rule is met now, or is no longer.</param>
/// <param name="Check">Its follow-up check does not reach the target now, or no longer fails to.</param>
internal sealed record FollowedChange(bool Rule, bool Check);

/// <summary>Where an objective in somebody's own words stands. Stored by name.</summary>
internal enum OwnTextState
{
    /// <summary>For a Supervisor's decision.</summary>
    Waiting,

    /// <summary>It is still a Pending objective: it can be changed and sent again, or withdrawn.</summary>
    Rejected,

    /// <summary>For this IEP. Final.</summary>
    Approved,
}

/// <param name="Direction">As in the catalog.</param>
internal sealed record QuantityUnit(BilingualText Unit, string Direction);

/// <summary>What the student does, in which condition, and how well.</summary>
internal sealed record ObjectiveWords(BilingualText Performance, BilingualText Condition, BilingualText Criterion);

/// <summary>An objective as it is put on an IEP.</summary>
/// <param name="Id">Of the entry of the catalog; null for one in somebody's own words.</param>
/// <param name="Target">Its own; null for a quantity without one.</param>
/// <param name="Quantity">What a quantity is counted in when it covers no point that says so.</param>
/// <param name="QuantityTarget">The target when neither the objective nor such a point has one.</param>
/// <param name="MasterySessions">With <paramref name="MasteryConsecutive"/>, its mastery rule.</param>
/// <param name="HasDefaultRule">The rule is the default one of the IEP: neither the objective nor a checklist gives it one.</param>
/// <param name="Sources">The diagnoses of the student that offer it.</param>
internal sealed record PickedObjective(
    Guid? Id, ObjectiveWords Wording, MeasurementType MeasurementType, decimal? Target, QuantityUnit? Quantity, decimal? QuantityTarget, int MasterySessions, bool MasteryConsecutive, bool HasDefaultRule, PickedEntry? Strategy,
    BilingualText? FamilyActivity, IReadOnlyList<PickedEntry> Sources);

/// <summary>What a person fills in on an objective.</summary>
/// <param name="Quantity">Only of a quantity.</param>
/// <param name="Trials">Only of a percent, like the minimum of attempts.</param>
internal sealed record ObjectiveEdit(
    MeasurementType MeasurementType, QuantityUnit? Quantity, decimal Target, int? Trials, int? MinimumAttempts, int MasterySessions, bool MasteryConsecutive,
    PickedEntry? Strategy, int? Priority);

/// <summary>A medical diagnosis or category of the student that offered an objective, with the names it had then.</summary>
internal sealed class IepObjectiveSource : IAuditable
{
    private IepObjectiveSource()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid ObjectiveId { get; private set; }

    // As in the medical diagnosis itself.
    [AuditIgnore]
    public Guid DiagnosisId { get; private set; }

    [AuditIgnore]
    public string DiagnosisCode { get; private set; } = string.Empty;

    [AuditIgnore]
    public string DiagnosisNameAr { get; private set; } = string.Empty;

    [AuditIgnore]
    public string DiagnosisNameEn { get; private set; } = string.Empty;

    public PickedEntry Diagnosis => new(DiagnosisId, DiagnosisCode, DiagnosisNameAr, DiagnosisNameEn);

    public static IepObjectiveSource Of(Guid iepId, Guid objectiveId, PickedEntry diagnosis) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        ObjectiveId = objectiveId,
        DiagnosisId = diagnosis.Id,
        DiagnosisCode = diagnosis.Code,
        DiagnosisNameAr = diagnosis.NameAr,
        DiagnosisNameEn = diagnosis.NameEn,
    };
}

/// <summary>An objective of an IEP (glossary: Objective), with the wording it had in the catalog when it was picked, or in somebody's own
/// words. The latter is a Pending objective until a Supervisor approves it.</summary>
internal sealed class IepObjective : IAuditable
{
    /// <summary>With fewer attempts in a session, a percent says too little.</summary>
    public const int DefaultMinimumAttempts = 5;

    /// <summary>The highest target of a quantity, and its highest baseline.</summary>
    public const int MaxQuantity = 1_000_000;

    private readonly List<IepObjectiveSource> sources = [];
    private readonly List<ObjectiveMark> marks = [];

    private IepObjective()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid GoalId { get; private set; }

    /// <summary>The entry of the catalog. An IEP has it once, beside those that were stopped. Null for one in own words, also after
    /// that joined the catalog.</summary>
    public Guid? CatalogObjectiveId { get; private set; }

    /// <summary>When it was put on this IEP.</summary>
    public DateTimeOffset AddedAt { get; private set; }

    /// <summary>Since when sessions can work on it, once the IEP is Active: on one in own words since a Supervisor approved it.</summary>
    public DateTimeOffset WorkedOnSince => OwnText == OwnTextState.Approved && DecidedAt > AddedAt ? DecidedAt.Value : AddedAt;

    /// <summary>The objective of the earlier IEP that this one goes on with. Null for one that began here.</summary>
    public Guid? CarriedOverFromId { get; private set; }

    // Own words can say something about the student.
    [AuditIgnore]
    public string? PerformanceAr { get; private set; }

    [AuditIgnore]
    public string? PerformanceEn { get; private set; }

    [AuditIgnore]
    public string? ConditionAr { get; private set; }

    [AuditIgnore]
    public string? ConditionEn { get; private set; }

    [AuditIgnore]
    public string? CriterionAr { get; private set; }

    [AuditIgnore]
    public string? CriterionEn { get; private set; }

    /// <summary>Null for an objective of the catalog, like the author and <see cref="SentAt"/>.</summary>
    public OwnTextState? OwnText { get; private set; }

    /// <summary>Who wrote it. It stays the same when somebody else changes the wording.</summary>
    public Guid? AuthorId { get; private set; }

    /// <summary>The last time it was sent for a decision.</summary>
    public DateTimeOffset? SentAt { get; private set; }

    /// <summary>The last decision; null while it waits.</summary>
    public DateTimeOffset? DecidedAt { get; private set; }
    public Guid? DecidedBy { get; private set; }

    /// <summary>Only while it is rejected.</summary>
    [AuditIgnore]
    public string? RejectReason { get; private set; }

    /// <summary>In place of the reason, when the system rejected it. Then nobody decided.</summary>
    public SystemRejection? RejectCode { get; private set; }

    /// <summary>Says nothing while <see cref="IsPending"/>. Only <see cref="Become(IepObjectiveStatus)"/> sets it.</summary>
    public IepObjectiveStatus Status { get; private set; }

    /// <summary>Since when it is Rule met; null in every other status.</summary>
    public DateTimeOffset? RuleMetAt { get; private set; }
    public MeasurementType MeasurementType { get; private set; }

    // Only of a quantity. It starts with those of the first quantity it covers. The unit can be in own words too.
    [AuditIgnore]
    public string? UnitAr { get; private set; }

    [AuditIgnore]
    public string? UnitEn { get; private set; }
    public string? Direction { get; private set; }

    /// <summary>Only of a percent: how many are planned for a session; null when nobody said.</summary>
    public int? Trials { get; private set; }

    /// <summary>Only of a percent: a session with fewer attempts does not count toward mastery.</summary>
    public int? MinimumAttempts { get; private set; }

    /// <summary>In the measure of the objective. Null when no point it covers has a score that can be read in it.</summary>
    [AuditIgnore]
    public decimal? Baseline { get; private set; }

    /// <summary>The day of the score, the last one when there are several.</summary>
    public DateOnly? BaselineOn { get; private set; }

    /// <summary>A Supervisor set the baseline, so it no longer follows the points.</summary>
    public bool IsBaselineCorrected { get; private set; }

    /// <summary>The baseline is the latest result of the objective on the earlier IEP, so it does not follow the points either.</summary>
    public bool IsBaselineFromSession { get; private set; }
    public decimal? Target { get; private set; }
    public int MasterySessions { get; private set; }
    public bool MasteryConsecutive { get; private set; }

    /// <summary>The mastery rule is the default one of the IEP.</summary>
    public bool HasDefaultRule { get; private set; }

    /// <summary>1 comes first.</summary>
    [AuditIgnore]
    public int? Priority { get; private set; }

    /// <summary>The user who works on it with the student; null while there is none.</summary>
    public Guid? ResponsibleId { get; private set; }
    public Guid? StrategyId { get; private set; }
    public string? StrategyCode { get; private set; }
    public string? StrategyNameAr { get; private set; }
    public string? StrategyNameEn { get; private set; }

    // It becomes the instruction of a family practice, which is left out too.
    [AuditIgnore]
    public string? FamilyActivityAr { get; private set; }

    [AuditIgnore]
    public string? FamilyActivityEn { get; private set; }

    /// <summary>The suggested family activity went to the family role once, so it does not go there again.</summary>
    public bool IsFamilyActivityTaken { get; private set; }

    [AuditIgnore]
    public string? StopReason { get; private set; }
    public DateTimeOffset? StoppedAt { get; private set; }
    public Guid? StoppedBy { get; private set; }

    /// <summary>The points it covered when it was stopped, for reference: another objective can take them since. Empty until
    /// then.</summary>
    public IReadOnlyList<Guid> StoppedPoints { get; private set; } = [];

    /// <summary>Only while it is Mastered, like the five after it. A reopening takes them off: the history of the IEP keeps them.</summary>
    public DateTimeOffset? MasteredAt { get; private set; }
    public Guid? MasteredBy { get; private set; }

    /// <summary>Always there when the mastery rule was not met.</summary>
    [AuditIgnore]
    public string? MasteryReason { get; private set; }

    /// <summary>From this day on its follow-up check can be recorded. Null when none is asked for.</summary>
    public DateOnly? CheckOn { get; private set; }
    public MasteryRuleState? RuleSinceMastery { get; private set; }

    /// <summary>Its follow-up check does not reach the target.</summary>
    public bool IsCheckNotReached { get; private set; }

    /// <summary>How often it was mastered. Each time can have a follow-up check of its own.</summary>
    public int MasteryNumber { get; private set; }

    /// <summary>Which mastery it stands in now; null when it is not Mastered.</summary>
    public int? CurrentMastery => Status == IepObjectiveStatus.Mastered ? MasteryNumber : null;

    /// <summary>The last time that it was reopened, and which day that was in the branch.</summary>
    public DateTimeOffset? ReopenedAt { get; private set; }
    public DateOnly? ReopenedOn { get; private set; }

    public IReadOnlyList<IepObjectiveSource> Sources => sources;

    /// <summary>When its target, mastery rule and baseline changed. Only its chart loads them.</summary>
    public IReadOnlyList<ObjectiveMark> Marks => marks;

    public PickedEntry? Strategy => StrategyId is { } id ? new PickedEntry(id, StrategyCode!, StrategyNameAr!, StrategyNameEn!) : null;

    public BilingualText Performance => new(PerformanceAr, PerformanceEn);

    /// <summary>A Pending objective (glossary): in own words, and no Supervisor has approved it, also when one rejected it. It has no
    /// status, no session is recorded against it, and it does not count toward the minimum to activate.</summary>
    public bool IsPending => OwnText is OwnTextState.Waiting or OwnTextState.Rejected;

    /// <summary>Nobody works on it any more: it stays for reference. A Mastered one can be reopened.</summary>
    public bool IsReadOnly => Status is IepObjectiveStatus.Mastered or IepObjectiveStatus.Stopped;

    /// <summary>Whether it can be flagged on an Active IEP (glossary: Needs review).</summary>
    public bool CanNeedReview => !IsPending && Status is IepObjectiveStatus.NotStarted or IepObjectiveStatus.InProgress;

    /// <param name="covered">The most important first; empty for an objective of a domain without points.</param>
    public static IepObjective Of(
        Guid iepId, Guid goalId, PickedObjective objective, IReadOnlyList<IepPoint> covered, Guid? responsibleId, DateTimeOffset now)
    {
        bool isQuantity = objective.MeasurementType == MeasurementType.Quantity;
        IepPoint? first = isQuantity ? covered.FirstOrDefault(p => p.Type == PointType.Quantity) : null;
        QuantityUnit? unit = first is not null ? new QuantityUnit(new BilingualText(first.UnitAr, first.UnitEn), first.Direction!)
            : isQuantity ? objective.Quantity : null;
        IepObjective added = new()
        {
            Id = Guid.CreateVersion7(),
            IepId = iepId,
            GoalId = goalId,
            CatalogObjectiveId = objective.Id,
            AddedAt = now,
            MeasurementType = objective.MeasurementType,
            UnitAr = unit?.Unit.Ar,
            UnitEn = unit?.Unit.En,
            Direction = unit?.Direction,
            MinimumAttempts = objective.MeasurementType == MeasurementType.PercentCorrect ? DefaultMinimumAttempts : null,
            Target = objective.Target ?? first?.Target ?? (isQuantity ? objective.QuantityTarget : null),
            MasterySessions = objective.MasterySessions,
            MasteryConsecutive = objective.MasteryConsecutive,
            HasDefaultRule = objective.HasDefaultRule,
            Priority = covered.Min(p => p.Priority),
            ResponsibleId = responsibleId,
            FamilyActivityAr = objective.FamilyActivity?.Ar,
            FamilyActivityEn = objective.FamilyActivity?.En,
        };
        added.Take(objective.Wording);
        added.Take(objective.Strategy);
        added.TakeBaselineOf(covered);
        added.sources.AddRange(objective.Sources.Select(s => IepObjectiveSource.Of(iepId, added.Id, s)));
        return added;
    }

    /// <summary>One in own words, which waits for a Supervisor.</summary>
    public static IepObjective Write(
        Guid iepId, Guid goalId, PickedObjective objective, IReadOnlyList<IepPoint> covered, Guid? responsibleId, Guid authorId, DateTimeOffset now)
    {
        IepObjective written = Of(iepId, goalId, objective, covered, responsibleId, now);
        (written.OwnText, written.AuthorId, written.SentAt) = (OwnTextState.Waiting, authorId, now);
        return written;
    }

    /// <summary>The same objective on the next IEP: with its wording, how it is measured and where it came from. Nobody has worked on it there
    /// yet.</summary>
    /// <param name="responsibleId">Null when nobody is.</param>
    public IepObjective CarryTo(Guid iepId, Guid goalId, StartingBaseline baseline, Guid? responsibleId, DateTimeOffset now)
    {
        IepObjective next = new()
        {
            Id = Guid.CreateVersion7(),
            IepId = iepId,
            GoalId = goalId,
            CatalogObjectiveId = CatalogObjectiveId,
            CarriedOverFromId = Id,
            AddedAt = now,
            OwnText = OwnText,
            AuthorId = AuthorId,
            SentAt = SentAt,
            DecidedAt = DecidedAt,
            DecidedBy = DecidedBy,
            MeasurementType = MeasurementType,
            UnitAr = UnitAr,
            UnitEn = UnitEn,
            Direction = Direction,
            Trials = Trials,
            MinimumAttempts = MinimumAttempts,
            Baseline = baseline.Value,
            BaselineOn = baseline.On,
            IsBaselineCorrected = baseline.IsCorrected,
            IsBaselineFromSession = baseline.IsFromSession,
            Target = Target,
            MasterySessions = MasterySessions,
            MasteryConsecutive = MasteryConsecutive,
            HasDefaultRule = HasDefaultRule,
            Priority = Priority,
            ResponsibleId = responsibleId,
            FamilyActivityAr = FamilyActivityAr,
            FamilyActivityEn = FamilyActivityEn,
            IsFamilyActivityTaken = IsFamilyActivityTaken,
        };
        next.Take(new ObjectiveWords(Performance, new BilingualText(ConditionAr, ConditionEn), new BilingualText(CriterionAr, CriterionEn)));
        next.Take(Strategy);
        next.sources.AddRange(sources.Select(s => IepObjectiveSource.Of(iepId, next.Id, s.Diagnosis)));
        return next;
    }

    /// <summary>Changes the wording of a Pending objective. One that was rejected is sent again by it, also with the same wording: what was
    /// wrong can be another value.</summary>
    public IReadOnlyList<IepChange> Reword(ObjectiveWords next, DateTimeOffset now)
    {
        (string Field, BilingualText Before, BilingualText After)[] texts =
        [
            ("performance", Performance, next.Performance),
            ("condition", new BilingualText(ConditionAr, ConditionEn), next.Condition),
            ("criterion", new BilingualText(CriterionAr, CriterionEn), next.Criterion),
        ];
        Take(next);
        IepChange[] changes = [.. texts.Where(t => t.Before != t.After).Select(t => ChangeOf(t.Field, IepValue.Of(t.Before), IepValue.Of(t.After)))];
        if (OwnText != OwnTextState.Rejected)
        {
            return changes;
        }

        (SentAt, DecidedAt, DecidedBy, RejectReason, RejectCode) = (now, null, null, null, null);
        return [Become(OwnTextState.Waiting), .. changes];
    }

    /// <summary>For this IEP.</summary>
    public IReadOnlyList<IepChange> Approve(Guid by, DateTimeOffset now)
    {
        (DecidedAt, DecidedBy) = (now, by);
        return [Become(OwnTextState.Approved)];
    }

    public IReadOnlyList<IepChange> Reject(string reason, Guid by, DateTimeOffset now)
    {
        (DecidedAt, DecidedBy, RejectReason) = (now, by, reason);
        return [Become(OwnTextState.Rejected), ChangeOf("reason", null, IepValue.Of(reason))];
    }

    /// <summary>By the system, because the IEP ended while it waited.</summary>
    public IReadOnlyList<IepChange> RejectAsEnded(DateTimeOffset now)
    {
        (DecidedAt, RejectCode) = (now, SystemRejection.IepEnded);
        return [Become(OwnTextState.Rejected), ChangeOf("reasonCode", null, IepValue.Of(RejectCode.ToString()))];
    }

    private IepChange Become(OwnTextState next)
    {
        IepChange change = ChangeOf("ownText", IepValue.Of(OwnText.ToString()), IepValue.Of(next.ToString()));
        OwnText = next;
        return change;
    }

    public void GoBy(int masterySessions, bool masteryConsecutive) =>
        (MasterySessions, MasteryConsecutive) = (masterySessions, masteryConsecutive);

    /// <summary>
    /// The baseline is read again when the objective covers other points or is measured in another way. One that a Supervisor
    /// corrected or that a session gave stays when only the points change: in another measure its number means nothing.
    /// </summary>
    /// <param name="before">The points it covered, the most important first, like <paramref name="covered"/>.</param>
    /// <returns>What changed: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> Change(ObjectiveEdit next, IReadOnlyList<IepPoint> before, IReadOnlyList<IepPoint> covered)
    {
        (string Field, IepValue? Value)[] old = [.. Values(before)];
        bool otherMeasure = !IsMeasuredIn(next.MeasurementType, next.Quantity?.Unit);
        bool otherRule = (MasterySessions, MasteryConsecutive) != (next.MasterySessions, next.MasteryConsecutive);
        (MeasurementType, UnitAr, UnitEn, Direction) = (next.MeasurementType, next.Quantity?.Unit.Ar, next.Quantity?.Unit.En, next.Quantity?.Direction);
        (Target, Trials, MinimumAttempts, Priority) = (next.Target, next.Trials, next.MinimumAttempts, next.Priority);
        (MasterySessions, MasteryConsecutive, HasDefaultRule) = (next.MasterySessions, next.MasteryConsecutive, HasDefaultRule && !otherRule);
        Take(next.Strategy);
        if (otherMeasure || !IsBaselineCorrected && !IsBaselineFromSession && !before.ToHashSet().SetEquals(covered))
        {
            TakeBaselineOf(covered);
        }

        return [.. old.Zip(Values(covered)).Where(v => v.First.Value != v.Second.Value).Select(v => ChangeOf(v.First.Field, v.First.Value, v.Second.Value))];
    }

    /// <param name="unit">Null when it is no quantity.</param>
    public bool IsMeasuredIn(MeasurementType type, BilingualText? unit) => (MeasurementType, UnitAr, UnitEn) == (type, unit?.Ar, unit?.En);

    /// <summary>A Supervisor sets the baseline by hand.</summary>
    public IReadOnlyList<IepChange> CorrectBaseline(decimal baseline, DateOnly on, string reason)
    {
        if (Baseline == baseline && BaselineOn == on)
        {
            return [];
        }

        IepChange[] changes =
        [
            ChangeOf("baseline", IepValue.Of(Baseline), IepValue.Of(baseline)),
            ChangeOf("baselineOn", IepValue.Of(BaselineOn), IepValue.Of(on)),
            ChangeOf("reason", null, IepValue.Of(reason)),
        ];
        (Baseline, BaselineOn, IsBaselineCorrected, IsBaselineFromSession) = (baseline, on, true, false);
        return [.. changes.Where(c => c.Before != c.After)];
    }

    /// <summary>Gives it to somebody else.</summary>
    /// <param name="before">The name of the one who had it; null when nobody had.</param>
    public IReadOnlyList<IepChange> GiveTo(Guid userId, IepValue? before, IepValue after)
    {
        if (ResponsibleId == userId)
        {
            return [];
        }

        ResponsibleId = userId;
        return [ChangeOf("responsible", before, after)];
    }

    /// <summary>The family activity that the catalog suggests, the first time; null after that, and when there is none.</summary>
    public BilingualText? TakeFamilyActivity()
    {
        if (IsFamilyActivityTaken || (FamilyActivityAr, FamilyActivityEn) == (null, null))
        {
            return null;
        }

        IsFamilyActivityTaken = true;
        return new BilingualText(FamilyActivityAr, FamilyActivityEn);
    }

    /// <summary>It can go to the family role again.</summary>
    public void ReturnFamilyActivity() => IsFamilyActivityTaken = false;

    /// <param name="covered">The points it covers.</param>
    public IReadOnlyList<IepChange> Stop(string reason, IReadOnlyList<IepPoint> covered, Guid by, DateTimeOffset now)
    {
        (StopReason, StoppedAt, StoppedBy, StoppedPoints) = (reason, now, by, [.. covered.Select(p => p.Id)]);
        return [Become(IepObjectiveStatus.Stopped), ChangeOf("reason", null, IepValue.Of(reason))];
    }

    /// <param name="reason">Null for none, which only one that is Rule met can do without.</param>
    /// <param name="checkOn">Null when no follow-up check is asked for.</param>
    public IReadOnlyList<IepChange> Master(string? reason, DateOnly? checkOn, Guid by, DateTimeOffset now)
    {
        RuleSinceMastery = Status == IepObjectiveStatus.RuleMet ? MasteryRuleState.Met : MasteryRuleState.NotMet;
        (MasteredAt, MasteredBy, MasteryReason, CheckOn, IsCheckNotReached) = (now, by, reason, checkOn, false);
        MasteryNumber++;
        IepChange[] changes =
        [
            Become(IepObjectiveStatus.Mastered), ChangeOf("reason", null, IepValue.Of(reason)), ChangeOf("followUpCheckOn", null, IepValue.Of(checkOn)),
        ];
        return [.. changes.Where(c => c.Before != c.After)];
    }

    /// <summary>The skill is lost, so it is worked on again.</summary>
    /// <param name="today">In the branch.</param>
    public IReadOnlyList<IepChange> Reopen(DateOnly today, DateTimeOffset now)
    {
        (MasteredAt, MasteredBy, MasteryReason, CheckOn, RuleSinceMastery, IsCheckNotReached) = (null, null, null, null, null, false);
        (ReopenedAt, ReopenedOn) = (now, today);
        return [Become(IepObjectiveStatus.InProgress)];
    }

    /// <summary>Whether this result is the follow-up check of the mastery that it stands in now.</summary>
    public bool IsCheckedBy(SessionResult? result) => CurrentMastery is { } now && result?.CheckOfMastery == now;

    /// <summary>Whether the edit gives it another target in the measure that it has. In another measure the two numbers cannot be compared.</summary>
    public bool ChangesTarget(ObjectiveEdit next) => Target != next.Target && IsMeasuredIn(next.MeasurementType, next.Quantity?.Unit);

    /// <summary>Whether the edit leaves everything but the target and the mastery rule as it is. The points are not in it.</summary>
    public bool KeepsTheRest(ObjectiveEdit next) =>
        IsMeasuredIn(next.MeasurementType, next.Quantity?.Unit)
            && (Direction, Trials, MinimumAttempts, Priority, StrategyId)
                == (next.Quantity?.Direction, next.Trials, next.MinimumAttempts, next.Priority, next.Strategy?.Id);

    /// <summary>Takes the status that its sessions give it. What a Supervisor decided stays, and a Pending one has none. A Mastered one keeps beside it what
    /// the sessions say by now about its mastery rule and its follow-up check.</summary>
    public FollowedChange Follow(ObjectiveProgress progress, DateTimeOffset now)
    {
        if (Status == IepObjectiveStatus.Mastered)
        {
            (bool wasLost, bool wasNotReached) = (RuleSinceMastery == MasteryRuleState.NoLongerMet, IsCheckNotReached);
            RuleSinceMastery = progress.IsRuleMet ? MasteryRuleState.Met
                : RuleSinceMastery == MasteryRuleState.NotMet ? MasteryRuleState.NotMet
                : MasteryRuleState.NoLongerMet;
            IsCheckNotReached = progress.IsHolding == false;
            return new FollowedChange(wasLost != (RuleSinceMastery == MasteryRuleState.NoLongerMet), wasNotReached != IsCheckNotReached);
        }

        if (IsReadOnly || IsPending)
        {
            return new FollowedChange(false, false);
        }

        bool wasMet = Status == IepObjectiveStatus.RuleMet;
        DateTimeOffset? metAt = RuleMetAt;
        Become(progress.Status);
        RuleMetAt = Status == IepObjectiveStatus.RuleMet ? metAt ?? now : null;
        return new FollowedChange(wasMet != (Status == IepObjectiveStatus.RuleMet), false);
    }

    /// <summary>The one way to another status.</summary>
    private IepChange Become(IepObjectiveStatus next)
    {
        IepChange change = ChangeOf("status", IepValue.Of(Status.ToString()), IepValue.Of(next.ToString()));
        (Status, RuleMetAt) = (next, null);
        return change;
    }

    /// <summary>Makes a change of it, and marks for the chart what is another one after it.</summary>
    public IReadOnlyList<IepChange> Marked(Func<IReadOnlyList<IepChange>> change, DateTimeOffset now)
    {
        (ProgressTerms before, MeasurementType type, BilingualText unit) = (ProgressTerms.Of(this), MeasurementType, new BilingualText(UnitAr, UnitEn));
        IReadOnlyList<IepChange> changes = change();
        marks.AddRange(IsMeasuredIn(type, unit) ? ObjectiveMark.Between(Id, before, ProgressTerms.Of(this), now) : [ObjectiveMark.OfMeasure(Id, now)]);
        return changes;
    }

    /// <summary>A change of one of its fields, which names the objective.</summary>
    public IepChange ChangeOf(string field, IepValue? before, IepValue? after) => new(field, before, after, IepValue.Of(Performance));

    /// <summary>What an edit can change, as the history shows it, always in this order.</summary>
    private IEnumerable<(string Field, IepValue? Value)> Values(IReadOnlyList<IepPoint> covered) =>
    [
        ("points", IepPoint.NamesOf(covered)),
        ("measurementType", IepValue.Of(MeasurementType.ToString())),
        ("unit", IepValue.Of(new BilingualText(UnitAr, UnitEn))),
        ("direction", IepValue.Of(Direction)),
        ("target", IepValue.Of(Target)),
        ("trials", IepValue.Of(Trials)),
        ("minimumAttempts", IepValue.Of(MinimumAttempts)),
        ("masteryRule.sessions", IepValue.Of(MasterySessions)),
        ("masteryRule.consecutive", IepValue.Of(MasteryConsecutive ? "true" : "false")),
        ("strategy", Strategy is { } strategy ? IepValue.Of(strategy) : null),
        ("priority", IepValue.Of(Priority)),
        ("baseline", IepValue.Of(Baseline)),
        ("baselineOn", IepValue.Of(BaselineOn)),
    ];

    private void Take(ObjectiveWords wording)
    {
        (PerformanceAr, PerformanceEn) = (wording.Performance.Ar, wording.Performance.En);
        (ConditionAr, ConditionEn) = (wording.Condition.Ar, wording.Condition.En);
        (CriterionAr, CriterionEn) = (wording.Criterion.Ar, wording.Criterion.En);
    }

    private void Take(PickedEntry? strategy) =>
        (StrategyId, StrategyCode, StrategyNameAr, StrategyNameEn) = (strategy?.Id, strategy?.Code, strategy?.NameAr, strategy?.NameEn);

    /// <summary>The average of the scores that can be read in the measure of the objective: for yes or no items, the share
    /// answered yes. A quantity is read only from those in its unit, a rating or a percent only from ratings and yes or no
    /// items.</summary>
    private void TakeBaselineOf(IReadOnlyList<IepPoint> covered)
    {
        IepPoint[] scored = [.. covered.Where(p => ScoreOf(p) is not null)];
        Baseline = scored.Length == 0 ? null : decimal.Round(scored.Average(p => ScoreOf(p)!.Value), 2);
        BaselineOn = scored.Max(p => p.ScoredOn);
        (IsBaselineCorrected, IsBaselineFromSession) = (false, false);

        decimal? ScoreOf(IepPoint point) => MeasurementType switch
        {
            MeasurementType.Quantity => point.UnitAr == UnitAr && point.UnitEn == UnitEn ? point.Value : null,
            MeasurementType.PercentCorrect => point.Percentage,
            _ => point.Percentage / 10,
        };
    }
}
