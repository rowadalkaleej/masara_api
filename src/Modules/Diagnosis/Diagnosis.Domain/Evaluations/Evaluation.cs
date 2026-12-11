using SharedKernel;

namespace Diagnosis.Domain.Evaluations;

/// <summary>An answer: a score of the 0–10 rating, a number for a quantity, or not assessed / not applicable, with a
/// note.</summary>
internal sealed record Answer(ResultState State, int? Score, decimal? Number, string? Note, Guid? By, DateTimeOffset At);

/// <summary>What an item is built from (a metric resolved against the Catalog). <see cref="Unit"/> set = a quantity
/// against the target <see cref="Threshold"/>; otherwise rated 0–10.</summary>
internal sealed record ItemSource(
    Guid SkillId, int SkillRevision, string SkillCode, string NameAr, string NameEn, string? ObservableBehaviorAr, string? ObservableBehaviorEn,
    Guid HeadingId, string HeadingNameAr, string HeadingNameEn, Guid? DomainId, string? Unit, decimal? Threshold, bool HigherIsBetter, Respondent Respondent,
    bool Required, bool IsCore, IReadOnlyList<Guid> SourceDiagnosisIds, Guid DisciplineId, bool NeedsSubject, Guid? SubjectId);

/// <summary>A number of the rating as it was when the evaluation started (<c>evaluation_rating_levels</c>): an approved
/// evaluation never changes when the rating is edited later.</summary>
internal sealed class EvaluationRatingLevel
{
    private EvaluationRatingLevel()
    {
    }

    public Guid Id { get; private set; }
    public Guid EvaluationId { get; private set; }
    public int Value { get; private set; }
    public string MeaningAr { get; private set; } = null!;
    public string MeaningEn { get; private set; } = null!;

    public static EvaluationRatingLevel Create(int value, string meaningAr, string meaningEn) =>
        new() { Id = Guid.CreateVersion7(), Value = value, MeaningAr = meaningAr, MeaningEn = meaningEn };
}

/// <summary>
/// An evaluation of a student (R6): items = the core metrics plus the metrics of the student's open diagnoses, one per
/// skill, grouped in sections per discipline. Assignees fill and submit their section (E4); once every section is
/// submitted, weak points get default decisions (E9) that the supervisor sets and approves (E2), choosing what parents
/// see (E6). Approved and cancelled evaluations are read-only.
/// </summary>
internal sealed class Evaluation : IAuditable
{
    public const int TextMaxLength = 4000;

    private readonly List<EvaluationSection> _sections = [];
    private readonly List<EvaluationItem> _items = [];
    private readonly List<EvaluationRatingLevel> _rating = [];

    private Evaluation()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid? AcademicYearId { get; private set; }
    public Guid TypeId { get; private set; }

    /// <summary>The type's purpose, copied at start (a type's purpose never changes).</summary>
    public EvaluationPurpose Purpose { get; private set; }

    public EvaluationStatus Status { get; private set; }

    /// <summary>A staff score below this is a weak point (Q2): the default when started; the supervisor may change it
    /// until approval.</summary>
    public int WeakBelow { get; private set; }

    public Guid? PreviousEvaluationId { get; private set; }
    public string? Reason { get; private set; }
    public string? Summary { get; private set; }
    public ParentVisibility ParentVisibility { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public Guid? StartedBy { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public uint Version { get; private set; }

    public IReadOnlyList<EvaluationSection> Sections => _sections;
    public IReadOnlyList<EvaluationItem> Items => _items;
    public IReadOnlyList<EvaluationRatingLevel> Rating => [.. _rating.OrderBy(r => r.Value)];

    public bool IsLocked => Status is EvaluationStatus.Approved or EvaluationStatus.Cancelled;

    /// <summary>Parents answer their items until the evaluation is submitted (E1).</summary>
    public bool ParentQuestionnaireOpen => Status == EvaluationStatus.InProgress && _items.Any(i => i.IsActive && i.Respondent != Respondent.Staff);

    public static Evaluation Start(
        Guid studentId, Guid branchId, Guid? yearId, EvaluationType type, IEnumerable<RatingLevel> rating, int weakBelow, Guid? previousId, string? reason,
        Guid? by, DateTimeOffset now)
    {
        Evaluation evaluation = new()
        {
            Id = Guid.CreateVersion7(), StudentId = studentId, BranchId = branchId, AcademicYearId = yearId, TypeId = type.Id, Purpose = type.Purpose,
            Status = EvaluationStatus.InProgress, WeakBelow = weakBelow, PreviousEvaluationId = previousId,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), StartedAt = now, StartedBy = by, ParentVisibility = ParentVisibility.None,
        };
        evaluation._rating.AddRange(rating.Select(r => EvaluationRatingLevel.Create(r.Value, r.MeaningAr, r.MeaningEn)));
        return evaluation;
    }

    /// <summary>Q2: the supervisor moves the weak-point line before approval; the weak points are computed again.</summary>
    public void SetWeakBelow(int weakBelow)
    {
        WeakBelow = weakBelow;
        ComputeWeakPoints();
    }

    /// <summary>Marks every active item weak or not against the current line (defaults set on new weak points).</summary>
    public void ComputeWeakPoints()
    {
        foreach (EvaluationItem item in _items.Where(i => i.IsActive))
        {
            item.ComputeWeak(WeakBelow);
        }
    }

    public EvaluationSection SectionFor(Guid disciplineId, bool needsSubject, Guid? subjectId)
    {
        Guid? subject = needsSubject ? subjectId : null;
        EvaluationSection? section = _sections.FirstOrDefault(s => s.DisciplineId == disciplineId && s.SubjectId == subject);
        if (section is null)
        {
            section = EvaluationSection.Create(Id, disciplineId, subject);
            _sections.Add(section);
        }

        return section;
    }

    /// <summary>Adds an item (one per skill). A submitted evaluation goes back in progress, since the new item still
    /// needs an answer; a submitted section is reopened.</summary>
    public EvaluationItem? AddItem(ItemSource source)
    {
        if (_items.Any(i => i.IsActive && i.SkillId == source.SkillId))
        {
            return null;
        }

        EvaluationSection section = SectionFor(source.DisciplineId, source.NeedsSubject, source.SubjectId);
        var item = EvaluationItem.Create(Id, section.Id, source, _items.Count + 1);
        _items.Add(item);
        if (section.Status == SectionStatus.Submitted)
        {
            section.Reopen(null);
        }

        if (Status == EvaluationStatus.Submitted)
        {
            Status = EvaluationStatus.InProgress;
            SubmittedAt = null;
        }

        return item;
    }

    public static void RemoveItem(EvaluationItem item, string? reason) => item.Remove(reason);

    /// <summary>Submits a section; returns true when every section with items is now submitted (the evaluation waits
    /// for the decisions, with defaults set on weak points).</summary>
    public bool SubmitSection(EvaluationSection section, Guid? by, DateTimeOffset now)
    {
        section.Submit(by, now);
        IEnumerable<EvaluationSection> active = _sections.Where(s => _items.Any(i => i.IsActive && i.SectionId == s.Id));
        if (!active.All(s => s.Status == SectionStatus.Submitted))
        {
            return false;
        }

        Status = EvaluationStatus.Submitted;
        SubmittedAt = now;
        ComputeWeakPoints();
        return true;
    }

    public void ReturnSection(EvaluationSection section, string reason)
    {
        section.Reopen(reason);
        Status = EvaluationStatus.InProgress;
        SubmittedAt = null;
        ComputeWeakPoints();
    }

    public bool SectionComplete(EvaluationSection section) =>
        _items.Where(i => i.IsActive && i.SectionId == section.Id && i.Required && i.Respondent != Respondent.Parent).All(i => i.Staff is not null);

    public void SetSummary(string? summary) => Summary = string.IsNullOrWhiteSpace(summary) ? null : summary.Trim();

    public bool AllWeakDecided => _items.Where(i => i.IsActive && i.IsWeak).All(i => i.Decision is not null);

    public void Approve(ParentVisibility visibility, Guid? by, DateTimeOffset now)
    {
        ParentVisibility = visibility;
        Status = EvaluationStatus.Approved;
        ApprovedAt = now;
        ApprovedBy = by;
    }

    /// <summary>The student moved to another branch: an evaluation still running continues there; a finished one keeps
    /// the branch it ran in.</summary>
    public void FollowStudent(Guid branchId)
    {
        if (Status is EvaluationStatus.InProgress or EvaluationStatus.Submitted)
        {
            BranchId = branchId;
        }
    }

    public void Cancel(string? reason, DateTimeOffset now)
    {
        Status = EvaluationStatus.Cancelled;
        CancelledAt = now;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            Reason = reason.Trim();
        }
    }
}

internal sealed class EvaluationSection
{
    private EvaluationSection()
    {
    }

    public Guid Id { get; private set; }
    public Guid EvaluationId { get; private set; }
    public Guid DisciplineId { get; private set; }
    public Guid? SubjectId { get; private set; }
    public Guid? AssigneeId { get; private set; }
    public SectionStatus Status { get; private set; }
    public string? Strengths { get; private set; }
    public string? Weaknesses { get; private set; }
    public string? ReturnReason { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public Guid? SubmittedBy { get; private set; }

    public static EvaluationSection Create(Guid evaluationId, Guid disciplineId, Guid? subjectId) =>
        new() { Id = Guid.CreateVersion7(), EvaluationId = evaluationId, DisciplineId = disciplineId, SubjectId = subjectId, Status = SectionStatus.Open };

    public void Assign(Guid? userId) => AssigneeId = userId;

    public void SetTexts(string? strengths, string? weaknesses)
    {
        Strengths = string.IsNullOrWhiteSpace(strengths) ? null : strengths.Trim();
        Weaknesses = string.IsNullOrWhiteSpace(weaknesses) ? null : weaknesses.Trim();
    }

    public void Submit(Guid? by, DateTimeOffset now)
    {
        Status = SectionStatus.Submitted;
        SubmittedAt = now;
        SubmittedBy = by;
        ReturnReason = null;
    }

    public void Reopen(string? reason)
    {
        Status = reason is null ? SectionStatus.Open : SectionStatus.Returned;
        ReturnReason = reason;
        SubmittedAt = null;
        SubmittedBy = null;
    }
}

/// <summary>Which diagnosis (definition) an item comes from (<c>evaluation_item_sources</c>).</summary>
internal sealed class EvaluationItemSource
{
    private EvaluationItemSource()
    {
    }

    public Guid Id { get; private set; }
    public Guid ItemId { get; private set; }
    public Guid DiagnosisId { get; private set; }

    public static EvaluationItemSource Create(Guid diagnosisId) => new() { Id = Guid.CreateVersion7(), DiagnosisId = diagnosisId };
}

/// <summary>The staff's or the parent's answer to an item (<c>evaluation_item_answers</c>, one per respondent).</summary>
internal sealed class EvaluationAnswer
{
    private EvaluationAnswer()
    {
    }

    public Guid Id { get; private set; }
    public Guid ItemId { get; private set; }
    public Respondent Respondent { get; private set; }
    public ResultState State { get; private set; }
    public int? Score { get; private set; }
    public decimal? Number { get; private set; }
    public string? Note { get; private set; }
    public Guid? AnsweredBy { get; private set; }
    public DateTimeOffset AnsweredAt { get; private set; }

    public static EvaluationAnswer Create(Respondent respondent, Answer a) =>
        new()
        {
            Id = Guid.CreateVersion7(), Respondent = respondent, State = a.State, Score = a.Score, Number = a.Number, Note = a.Note, AnsweredBy = a.By,
            AnsweredAt = a.At,
        };

    public void Set(Answer a)
    {
        State = a.State;
        Score = a.Score;
        Number = a.Number;
        Note = a.Note;
        AnsweredBy = a.By;
        AnsweredAt = a.At;
    }

    public Answer ToAnswer() => new(State, Score, Number, Note, AnsweredBy, AnsweredAt);
}

internal sealed class EvaluationItem
{
    public const int NoteMaxLength = 1000;

    private readonly List<EvaluationItemSource> _sources = [];
    private readonly List<EvaluationAnswer> _answers = [];

    private EvaluationItem()
    {
    }

    public Guid Id { get; private set; }
    public Guid EvaluationId { get; private set; }
    public Guid SectionId { get; private set; }
    public int Sequence { get; private set; }
    public Guid SkillId { get; private set; }
    public int SkillRevision { get; private set; }
    public string SkillCode { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public string? ObservableBehaviorAr { get; private set; }
    public string? ObservableBehaviorEn { get; private set; }
    public Guid HeadingId { get; private set; }
    public string HeadingNameAr { get; private set; } = null!;
    public string HeadingNameEn { get; private set; } = null!;
    public Guid? DomainId { get; private set; }
    public string? Unit { get; private set; }
    public decimal? Threshold { get; private set; }
    public bool HigherIsBetter { get; private set; }
    public Respondent Respondent { get; private set; }
    public bool Required { get; private set; }
    public bool IsCore { get; private set; }
    public bool IsActive { get; private set; }
    public string? RemovedReason { get; private set; }
    public bool IsWeak { get; private set; }
    public WeakPointDecision? Decision { get; private set; }
    public int? Priority { get; private set; }
    public string? DecisionNote { get; private set; }

    public IReadOnlyList<EvaluationItemSource> Sources => _sources;
    public IReadOnlyList<EvaluationAnswer> Answers => _answers;
    public IReadOnlyList<Guid> SourceDiagnosisIds => [.. _sources.Select(s => s.DiagnosisId)];
    public bool IsQuantity => Unit is not null;
    public Answer? Staff => _answers.FirstOrDefault(a => a.Respondent == Respondent.Staff)?.ToAnswer();
    public Answer? Parent => _answers.FirstOrDefault(a => a.Respondent == Respondent.Parent)?.ToAnswer();

    public static EvaluationItem Create(Guid evaluationId, Guid sectionId, ItemSource s, int sequence)
    {
        EvaluationItem item = new()
        {
            Id = Guid.CreateVersion7(), EvaluationId = evaluationId, SectionId = sectionId, Sequence = sequence, SkillId = s.SkillId, SkillRevision = s.SkillRevision,
            SkillCode = s.SkillCode, NameAr = s.NameAr, NameEn = s.NameEn, ObservableBehaviorAr = s.ObservableBehaviorAr, ObservableBehaviorEn = s.ObservableBehaviorEn,
            HeadingId = s.HeadingId, HeadingNameAr = s.HeadingNameAr, HeadingNameEn = s.HeadingNameEn, DomainId = s.DomainId,
            Unit = string.IsNullOrWhiteSpace(s.Unit) ? null : s.Unit.Trim(), Threshold = string.IsNullOrWhiteSpace(s.Unit) ? null : s.Threshold,
            HigherIsBetter = s.HigherIsBetter, Respondent = s.Respondent, Required = s.Required, IsCore = s.IsCore, IsActive = true,
        };
        item._sources.AddRange(s.SourceDiagnosisIds.Distinct().Select(EvaluationItemSource.Create));
        return item;
    }

    public void Remove(string? reason)
    {
        IsActive = false;
        RemovedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }

    /// <summary>Whether an answer fits the item: a score 0–10, or a number for a quantity.</summary>
    /// <summary>The largest quantity an answer or target may hold (the columns are numeric(12,3)).</summary>
    public const decimal NumberLimit = 999_999_999m;

    public bool Fits(ResultState state, int? score, decimal? number) => state switch
    {
        ResultState.Scored when !IsQuantity => score is >= RatingLevel.Lowest and <= RatingLevel.Highest && number is null,
        ResultState.Scored => number is >= -NumberLimit and <= NumberLimit && score is null,
        _ => score is null && number is null,
    };

    public void AnswerStaff(Answer? answer) => SetAnswer(Respondent.Staff, answer);

    public void AnswerParent(Answer? answer) => SetAnswer(Respondent.Parent, answer);

    /// <summary>Q2: a staff score below <paramref name="weakBelow"/> (or a quantity on the wrong side of its target) is a
    /// weak point, by default added to the IEP.</summary>
    public void ComputeWeak(int weakBelow)
    {
        IsWeak = Staff is { State: ResultState.Scored } answer && Respondent != Respondent.Parent && Meets(answer, weakBelow) == false;
        if (IsWeak)
        {
            // A required metric goes to the IEP by default; an optional one is monitored (W6).
            Decision ??= Required ? WeakPointDecision.AddToIep : WeakPointDecision.Monitor;
        }
        else
        {
            Decision = null;
            Priority = null;
            DecisionNote = null;
        }
    }

    public void Decide(WeakPointDecision decision, int? priority, string? note)
    {
        Decision = decision;
        Priority = priority;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }

    /// <summary>Whether a scored answer is at or above the line (or meets the quantity's target); null when not
    /// scored.</summary>
    public bool? Meets(Answer? answer, int weakBelow)
    {
        if (answer is not { State: ResultState.Scored })
        {
            return null;
        }

        if (!IsQuantity)
        {
            return answer.Score is { } score ? score >= weakBelow : null;
        }

        return Threshold is { } t && answer.Number is { } n ? (HigherIsBetter ? n >= t : n <= t) : null;
    }

    private void SetAnswer(Respondent respondent, Answer? answer)
    {
        EvaluationAnswer? row = _answers.FirstOrDefault(a => a.Respondent == respondent);
        if (answer is null)
        {
            if (row is not null)
            {
                _answers.Remove(row);
            }
        }
        else if (row is null)
        {
            _answers.Add(EvaluationAnswer.Create(respondent, answer));
        }
        else
        {
            row.Set(answer);
        }
    }
}
