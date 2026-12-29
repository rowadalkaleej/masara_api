using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Contracts.GuardianView;
using Education.Contracts;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>The days that the page counts to a term: from its first day until the next one begins, so that the days between two terms belong to
/// the one before them. What came before the first term belongs to that one.</summary>
/// <param name="Term">Null while no term has begun: then there is one span, for everything.</param>
internal sealed record TermSpan(TermSummary? Term, DateOnly From, DateOnly To)
{
    /// <param name="begun">The terms that have begun, the first one first.</param>
    /// <returns>The current one last.</returns>
    public static IReadOnlyList<TermSpan> Of(IReadOnlyList<TermSummary> begun) => begun.Count == 0
        ? [new TermSpan(null, DateOnly.MinValue, DateOnly.MaxValue)]
        :
        [
            .. begun.Select((t, i) => new TermSpan(
                t, i == 0 ? DateOnly.MinValue : t.StartDate, i == begun.Count - 1 ? DateOnly.MaxValue : begun[i + 1].StartDate.AddDays(-1))),
        ];

    /// <summary>Whether something that ran on these days ran in the term.</summary>
    /// <param name="first">Null when it has no first day of its own.</param>
    /// <param name="last">Null when it still runs.</param>
    public bool Holds(DateOnly? first, DateOnly? last) => !(first > To) && !(last < From);
}

/// <summary>The terms by which the guardians read the IEPs of their child.</summary>
/// <param name="Listed">The current one, and the earlier ones in which an IEP that they see was in force. The first one first.</param>
/// <param name="Zone">Of the branch of the student.</param>
internal sealed record GuardianTerms(IReadOnlyList<TermSpan> Listed, TermSpan Current, TimeZoneInfo Zone)
{
    /// <summary>Null when it is not listed. A term in which only something hidden ran is refused like any other.</summary>
    /// <param name="termId">Null for the current one.</param>
    public TermSpan? Find(Guid? termId) => termId is { } id ? Listed.FirstOrDefault(s => s.Term?.Id == id) : Current;

    public bool WasInForceIn(IndividualPlan iep, TermSpan term) => WasInForceIn(iep, term, Zone);

    public static bool WasInForceIn(IndividualPlan iep, TermSpan term, TimeZoneInfo zone) => term.Holds(iep.StartDate, BranchDateReads.DateIn(zone, iep.EndedAt));
}

internal sealed class GuardianTermReads(IEducationDirectory education, BranchDateReads dates)
{
    /// <param name="seen">The IEPs that the guardians see something of.</param>
    public async Task<GuardianTerms> OfAsync(StudentSummary student, IReadOnlyList<IndividualPlan> seen, CancellationToken ct)
    {
        (TimeZoneInfo zone, DateOnly today) = await dates.ClockAsync(student, ct);
        IReadOnlyList<TermSpan> spans = TermSpan.Of(await education.GetTermsBegunByAsync(today, ct));
        TermSpan current = spans[^1];
        return new GuardianTerms([.. spans.Where(s => s == current || seen.Any(i => GuardianTerms.WasInForceIn(i, s, zone)))], current, zone);
    }
}

/// <summary>The first and the last day of a service within its IEP. One that came along from an earlier IEP can have begun before this
/// one.</summary>
internal sealed record ServiceDays(DateOnly First, DateOnly Last)
{
    /// <param name="iep">One that was activated.</param>
    /// <param name="start">Null: that of the IEP. So for <paramref name="end"/>.</param>
    /// <returns>Null when no day of it is within the IEP.</returns>
    public static ServiceDays? Within(IndividualPlan iep, DateOnly? start, DateOnly? end)
    {
        (DateOnly first, DateOnly last) = (iep.StartDate!.Value, iep.EndDate!.Value);
        first = start > first ? start.Value : first;
        last = end < last ? end.Value : last;
        return first <= last ? new ServiceDays(first, last) : null;
    }
}

/// <summary>What the guardians read of the present level. The system fills it in from the diagnosis, for the staff: with the names of all strengths
/// and weak points, and with what the sections say. For the guardians it has no line that only names an item which is no point of the IEP, and
/// none of a section that a Supervisor hides from them.</summary>
internal sealed class GuardianPresentLevelReads(IApprovedDiagnosisDirectory diagnoses, IGuardianVisibility visibility)
{
    /// <param name="iep">With its points.</param>
    public async Task<ShownPresentLevel> OfAsync(IndividualPlan iep, CancellationToken ct)
    {
        ApprovedSection[] sections = [.. (await diagnoses.GetAsync([iep.EducationalDiagnosisId], ct)).SelectMany(d => d.Sections)];
        IReadOnlySet<Guid> shown = await visibility.GetShownAsync([.. sections.Select(s => s.Id)], ct);
        ILookup<bool, string> texts = sections.SelectMany(s => ShownPresentLevel.LinesOf(s.Strengths).Concat(ShownPresentLevel.LinesOf(s.Needs)), (s, line) => (s.Id, line))
            .ToLookup(t => shown.Contains(t.Id), t => t.line);
        HashSet<string> leftOut = [.. sections.SelectMany(s => s.Items).SelectMany(i => new[] { i.NameAr.Trim(), i.NameEn.Trim() }), .. texts[false]];
        leftOut.ExceptWith(iep.Points.SelectMany(p => new[] { p.NameAr.Trim(), p.NameEn.Trim() }));
        leftOut.ExceptWith(texts[true]);
        return new ShownPresentLevel(leftOut);
    }
}

/// <param name="LeftOut">The lines that the guardians do not read.</param>
internal sealed record ShownPresentLevel(IReadOnlySet<string> LeftOut)
{
    public static IEnumerable<string> LinesOf(string? text) => (text ?? string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    /// <summary>By domain, without those that have nothing to read.</summary>
    /// <param name="iep">With its present levels.</param>
    public IReadOnlyList<GuardianPresentLevel> Of(IndividualPlan iep) =>
    [
        .. iep.PresentLevels.OrderBy(l => l.DomainCode, StringComparer.Ordinal).Select(l => new GuardianPresentLevel(
                new IepText(l.DomainNameAr, l.DomainNameEn), TextOf(l.StrengthsAr, l.StrengthsEn), TextOf(l.NeedsAr, l.NeedsEn)))
            .Where(l => (l.Strengths ?? l.Needs) is not null),
    ];

    /// <summary>Whether the guardians read something else after these changes of a present level.</summary>
    public bool IsChangedBy(IReadOnlyList<IepChange> changes) =>
        changes.Any(c => TextOf(c.Before?.Ar, c.Before?.En) != TextOf(c.After?.Ar, c.After?.En));

    /// <returns>Null when nothing is left in either language.</returns>
    private IepText? TextOf(string? ar, string? en) => (Of(ar), Of(en)) is var (inArabic, inEnglish) && (inArabic ?? inEnglish) is not null
        ? new IepText(inArabic, inEnglish) : null;

    private string? Of(string? text) => text is null ? null : Written.OrNull(string.Join('\n', text.Split('\n').Where(l => !LeftOut.Contains(l.Trim()))));
}

/// <summary>What the guardians see of an IEP, built part by part from what a Supervisor confirmed. It never starts from the answer for the
/// staff.</summary>
internal sealed class GuardianIepReads(IepDbContext db, IUserDirectory users, GuardianPresentLevelReads levels, ProgressReads progress)
{
    /// <summary>The IEPs of the student that the guardians see something of, the newest first. With their objectives.</summary>
    public Task<IReadOnlyList<IndividualPlan>> SeenAsync(Guid studentId, CancellationToken ct) => SeenAsync(studentId, ieps => ieps, ct);

    /// <summary>The same with everything that <see cref="OfAsync"/> shows.</summary>
    public Task<IReadOnlyList<IndividualPlan>> SeenWithPartsAsync(Guid studentId, CancellationToken ct) => SeenAsync(
        studentId,
        ieps => ieps.Include(i => i.Goals).Include(i => i.Behaviours).ThenInclude(b => b.Strategies).Include(i => i.Transition!.Actions)
            .Include(i => i.FamilyPractices).Include(i => i.PresentLevels).Include(i => i.Points), ct);

    private async Task<IReadOnlyList<IndividualPlan>> SeenAsync(
        Guid studentId, Func<IQueryable<IndividualPlan>, IQueryable<IndividualPlan>> with, CancellationToken ct) =>
    [
        .. (await with(db.Ieps.AsNoTracking().Where(i => i.StudentId == studentId && i.GuardianView != null).Include(i => i.Objectives)).AsSplitQuery().ToListAsync(ct))
            .Where(i => i.IsVisibleToGuardians).OrderByDescending(i => i.StartDate).ThenByDescending(i => i.CreatedAt),
    ];

    /// <param name="iep">One of <see cref="SeenWithPartsAsync"/>.</param>
    /// <param name="zone">Of the branch of the student.</param>
    public async Task<GuardianIep> OfAsync(IndividualPlan iep, TermSpan term, TimeZoneInfo zone, CancellationToken ct)
    {
        HashSet<string> parts = [.. iep.PartsSeenByGuardians];
        IepObjective[] objectives =
            [.. IepReads.InOrder(iep.Objectives.Where(o => !o.IsPending && term.Holds(null, BranchDateReads.DateIn(zone, o.StoppedAt))))];
        return new GuardianIep(iep.Id, iep.Status.ToString(), iep.StartDate!.Value, iep.EndDate!.Value, BranchDateReads.DateIn(zone, iep.EndedAt))
        {
            GoalsAndObjectives = parts.Contains(GuardianPart.GoalsAndObjectives) ? GoalsOf(iep, objectives) : null,
            Services = parts.Contains(GuardianPart.Services) ? await ServicesAsync(iep, term, ct) : null,
            Accommodations = parts.Contains(GuardianPart.Accommodations) ? await AccommodationsAsync(iep, ct) : null,
            Progress = parts.Contains(GuardianPart.Progress) && objectives.Length > 0 ? await ProgressAsync(iep, objectives, ct) : null,
            Placement = parts.Contains(GuardianPart.Placement) && iep.Placement is { } p
                ? new GuardianPlacement(p.Kind.ToString(), p.PeriodsPerWeek, p.SharedActivities) : null,
            SupportServices = parts.Contains(GuardianPart.SupportServices) ? await SupportServicesAsync(iep, term, ct) : null,
            TransitionPlan = parts.Contains(GuardianPart.TransitionPlan) ? TransitionOf(iep) : null,
            FamilyRole = parts.Contains(GuardianPart.FamilyRole) ? FamilyRoleOf(iep, objectives) : null,
            BehaviourPlan = parts.Contains(GuardianPart.BehaviourPlan) && iep.Behaviours.Count > 0 ? BehavioursOf(iep) : null,
            MedicalInformation = parts.Contains(GuardianPart.MedicalInformation) ? await MedicalAsync(iep, ct) : null,
            PresentLevel = parts.Contains(GuardianPart.PresentLevel) && (await levels.OfAsync(iep, ct)).Of(iep) is { Count: > 0 } level ? level : null,
            FamilyPriorities = parts.Contains(GuardianPart.FamilyPriorities) ? iep.FamilyPriorities : null,
            StudentViews = parts.Contains(GuardianPart.StudentViews) ? iep.StudentViews : null,
        };
    }

    private static IReadOnlyList<GuardianGoal> GoalsOf(IndividualPlan iep, IepObjective[] objectives) =>
    [
        .. ShownGoals(iep, objectives).Select(g => new GuardianGoal(
            NameOf(g.Domain), g.Subject is { } subject ? NameOf(subject) : null, [.. objectives.Where(o => o.GoalId == g.Id).Select(ObjectiveOf)])),
    ];

    /// <summary>A goal without an objective that the guardians see is left out.</summary>
    private static IReadOnlyList<IepGoal> ShownGoals(IndividualPlan iep, IepObjective[] objectives) =>
        IndividualPlan.InOrder(iep.Goals.Where(g => objectives.Any(o => o.GoalId == g.Id)));

    /// <summary>Not on how many sessions a percent is based, nor what was left out of it: that is for the staff.</summary>
    private async Task<GuardianProgress> ProgressAsync(IndividualPlan iep, IepObjective[] objectives, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, ObjectiveProgress> now = await progress.OfAsync(objectives, ct);
        IepProgressAverage whole = ProgressReads.ItemOf(ProgressReads.AverageOf(objectives, now));
        return new GuardianProgress(whole.Percent, whole.Mastered, whole.Of, [.. ShownGoals(iep, objectives).Select(GoalOf)]);

        GuardianGoalProgress GoalOf(IepGoal goal)
        {
            IepObjective[] own = [.. objectives.Where(o => o.GoalId == goal.Id)];
            ProgressAverage exact = ProgressReads.AverageOf(own, now);
            IepProgressAverage average = ProgressReads.ItemOf(exact);
            return new GuardianGoalProgress(
                NameOf(goal.Domain), goal.Subject is { } subject ? NameOf(subject) : null, average.Percent, average.Mastered, average.Of,
                exact.IsMastered,
                [
                    .. own.Select(o => (Objective: o, Progress: ProgressReads.ItemOf(o, now[o.Id]))).Select(o => new GuardianObjectiveProgress(
                        PerformanceOf(o.Objective), StatusOf(o.Objective.Status), o.Objective.MeasurementType.ToString(),
                        IepReads.TextOf(o.Objective.UnitAr, o.Objective.UnitEn), o.Progress.Percent, o.Progress.Latest)),
                ]);
        }
    }

    private static GuardianObjective ObjectiveOf(IepObjective o) => new(
        PerformanceOf(o), new IepText(o.ConditionAr, o.ConditionEn), new IepText(o.CriterionAr, o.CriterionEn), StatusOf(o.Status), o.MeasurementType.ToString(),
        IepReads.TextOf(o.UnitAr, o.UnitEn), o.Direction, o.Baseline, o.BaselineOn, o.Target);

    /// <summary>A status that is not named here is one that only the staff knows: a guardian reads that the child is working on it.</summary>
    private static string StatusOf(IepObjectiveStatus status) =>
        status is IepObjectiveStatus.NotStarted or IepObjectiveStatus.Mastered or IepObjectiveStatus.Stopped ? status.ToString() : "InProgress";

    private async Task<IReadOnlyList<GuardianService>> ServicesAsync(IndividualPlan iep, TermSpan term, CancellationToken ct)
    {
        List<SessionService> services = [.. (await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToListAsync(ct))
            .Where(s => term.Holds(s.StartDate, s.EndDate)).OrderBy(s => s.AddedAt).ThenBy(s => s.Id)];
        var providers = (await users.GetManyAsync(services.Select(s => s.ProviderId).Distinct(), ct))
            .ToDictionary(u => u.Id, u => new GuardianProvider(u.FullName, u.FullNameEn));
        return
        [
            .. from s in services
               let days = ServiceDays.Within(iep, s.StartDate, s.EndDate)
               where days is not null
               select new GuardianService(
                   NameOf(s.Entry), providers[s.ProviderId], s.SessionsPerWeek, s.SessionMinutes,
                   (s.IsGroup ? ServiceMode.Group : ServiceMode.Individual).ToString(), days.First, days.Last),
        ];
    }

    /// <summary>Without those that are only suggested, like the accommodations.</summary>
    private async Task<IReadOnlyList<GuardianSupportService>> SupportServicesAsync(IndividualPlan iep, TermSpan term, CancellationToken ct) =>
    [
        .. from s in await db.SupportServices.AsNoTracking().Where(s => s.IepId == iep.Id && s.AddedAt != null).ToListAsync(ct)
           let days = ServiceDays.Within(iep, s.StartDate, s.EndDate)
           where days is not null && term.Holds(s.StartDate, s.EndDate)
           orderby s.AddedAt, s.Id
           select new GuardianSupportService(NameOf(s.Entry), s.Goal, s.Activities, days.First, days.Last, s.OutsideCentre),
    ];

    private async Task<IReadOnlyList<GuardianAccommodation>> AccommodationsAsync(IndividualPlan iep, CancellationToken ct) =>
    [
        .. IepSupportReads.InOrder(
                await db.Accommodations.AsNoTracking().Include(a => a.Subjects).Where(a => a.IepId == iep.Id && a.AddedAt != null).ToListAsync(ct))
            .Select(a => new GuardianAccommodation(
                NameOf(a.Entry), a.Type.ToString(), a.Subjects.Count == 0,
                [.. a.Subjects.OrderBy(s => s.SubjectCode, StringComparer.Ordinal).Select(s => NameOf(s.Subject))], a.Note)),
    ];

    private static GuardianTransitionPlan? TransitionOf(IndividualPlan iep) => iep.Transition is { } plan
        ? new GuardianTransitionPlan(
            plan.Type.ToString(), plan.ExpectedOn,
            [
                .. plan.Actions.OrderBy(a => a.DueOn).ThenBy(a => a.Id).Select(a => new GuardianTransitionAction(a.Description, a.DueOn, a.DoneAt is not null)),
            ])
        : null;

    /// <summary>What the family practises at home.</summary>
    /// <param name="objectives">Those that the guardians may know of. One that was stopped is not practised any more.</param>
    public static IReadOnlyList<GuardianPractice> PracticesOf(IndividualPlan iep, IReadOnlyCollection<IepObjective> objectives) =>
    [
        .. iep.FamilyPractices.OrderBy(p => p.AddedAt).ThenBy(p => p.Id)
            .Select(p => (Practice: p, Objective: objectives.SingleOrDefault(o => o.Id == p.ObjectiveId && o.Status != IepObjectiveStatus.Stopped)))
            .Where(p => p.Objective is not null)
            .Select(p => new GuardianPractice(PerformanceOf(p.Objective!), new IepText(p.Practice.InstructionAr, p.Practice.InstructionEn))),
    ];

    private static GuardianFamilyRole? FamilyRoleOf(IndividualPlan iep, IepObjective[] objectives)
    {
        IReadOnlyList<GuardianPractice> practices = PracticesOf(iep, objectives);
        FamilyContact contact = iep.FamilyContact;
        return practices.Count == 0 && contact == new FamilyContact(null, null, null)
            ? null : new GuardianFamilyRole(practices, contact.ContactHow, contact.ContactHowOften, contact.Guidance);
    }

    private static IReadOnlyList<GuardianBehaviour> BehavioursOf(IndividualPlan iep) =>
    [
        .. iep.Behaviours.OrderBy(b => b.AddedAt).ThenBy(b => b.Id).Select(b => new GuardianBehaviour(
            b.Behaviour, b.Reason.ToString(), [.. b.Strategies.OrderBy(s => s.StrategyCode, StringComparer.Ordinal).Select(s => NameOf(s.Strategy))],
            b.Replacement, b.WhatToDo)),
    ];

    private async Task<GuardianMedicalInformation?> MedicalAsync(IndividualPlan iep, CancellationToken ct) =>
        await db.MedicalSupport.AsNoTracking().SingleOrDefaultAsync(m => m.IepId == iep.Id, ct) is { } medical
            && (medical.StaffNote ?? medical.Medications) is not null
                ? new GuardianMedicalInformation(medical.StaffNote, medical.Medications) : null;

    private static IepText PerformanceOf(IepObjective o) => new(o.PerformanceAr, o.PerformanceEn);

    private static IepText NameOf(PickedEntry entry) => new(entry.NameAr, entry.NameEn);
}

/// <summary>Being the child's guardian is the only thing that opens it, also for someone who works for the school.</summary>
internal sealed class GetGuardianIepHandler(IepAccess access, GuardianIepReads ieps, GuardianTermReads terms) : IQueryHandler<GetGuardianIepQuery, GuardianIepPage>
{
    public async Task<Result<GuardianIepPage>> HandleAsync(GetGuardianIepQuery query, CancellationToken ct = default)
    {
        if (await access.OwnChildAsync(query.StudentId, ct) is not { } student)
        {
            return IepErrors.StudentNotFound;
        }

        IReadOnlyList<IndividualPlan> seen = await ieps.SeenWithPartsAsync(student.Id, ct);
        GuardianTerms page = await terms.OfAsync(student, seen, ct);
        if (page.Find(query.TermId) is not { } chosen)
        {
            return IepErrors.GuardianTermNotFound;
        }

        List<GuardianIep> shown = [];
        foreach (IndividualPlan iep in seen.Where(i => page.WasInForceIn(i, chosen)))
        {
            shown.Add(await ieps.OfAsync(iep, chosen, page.Zone, ct));
        }

        return new GuardianIepPage(
            IepReads.StudentOf(student),
            [
                .. page.Listed.Where(s => s.Term is not null).Reverse()
                    .Select(s => new GuardianIepTerm(s.Term!.Id, s.Term.NameAr, s.Term.NameEn, s.Term.StartDate, s.Term.EndDate, s == page.Current)),
            ],
            chosen.Term?.Id, shown);
    }
}

// ---- what a Supervisor lets them see

/// <summary>The two edits of what the guardians see. An IEP that ended allows them too: what was shown by mistake can be hidden, and a
/// Cancelled one can be shown.</summary>
internal sealed class GuardianViewWrites(
    IepDbContext db, IepEditWrites edits, GuardianPresentLevelReads levels, GuardianSessionReads sessions, SessionFileNewsWrites fileNews)
{
    /// <param name="refusalOf">Why this IEP does not allow the edit; null when it does.</param>
    public async Task<Result<IepItem>> ChangeAsync(
        Guid id, uint? expectedVersion, Func<IndividualPlan, Error?> refusalOf, Func<IndividualPlan, DateTimeOffset, IReadOnlyList<IepChange>> edit,
        CancellationToken ct)
    {
        Result<IepToChange> found = await edits.FindAlsoEndedAsync(id, expectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (refusalOf(found.Value!.Iep) is { } refusal)
        {
            return refusal;
        }

        IReadOnlyList<string> before = [.. found.Value.Iep.PartsSeenByGuardians];
        ShownPresentLevel level = await levels.OfAsync(found.Value.Iep, ct);
        bool hasSession = await sessions.AnyAsync(id, ct);
        IepItem saved = await edits.SaveAsync(found.Value, IepHistoryKind.GuardianViewChanged, Change, ct);
        await fileNews.OfIepAsync(found.Value.Iep, edits.UserId, ct);
        await db.SaveChangesAsync(ct);
        return saved;

        IReadOnlyList<IepChange> Change(IndividualPlan iep, DateTimeOffset now)
        {
            IReadOnlyList<IepChange> changes = edit(iep, now);
            string[] shown = [.. iep.PartsSeenByGuardians.Except(before)];
            if (before.Count == 0 && shown.Length > 0)
            {
                edits.Tell(new IepShownToGuardian(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, edits.UserId));
            }
            else if (shown.Where(p => GuardianPart.HasSomethingToShow(iep, p, level, hasSession)).ToArray() is { Length: > 0 } news)
            {
                edits.Tell(new IepVisiblePartsChanged(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, news, edits.UserId));
            }

            return changes;
        }
    }
}

internal sealed class ChangeGuardianViewValidator : AbstractValidator<ChangeGuardianViewCommand>
{
    public ChangeGuardianViewValidator() => RuleFor(c => c.GuardianSees).AreGuardianParts();
}

internal sealed class ChangeGuardianViewHandler(GuardianViewWrites view, IepEditWrites edits) : ICommandHandler<ChangeGuardianViewCommand, IepItem>
{
    public Task<Result<IepItem>> HandleAsync(ChangeGuardianViewCommand command, CancellationToken ct = default)
    {
        Result<IReadOnlyList<string>> next = GuardianParts.Of(command.GuardianSees!);
        return view.ChangeAsync(
            command.Id, command.ExpectedVersion, i => i.GuardianView is null ? IepErrors.GuardianViewNeedsActivation : next.IsFailure ? next.Error : null,
            (i, now) => i.ChangeGuardianView(next.Value!, edits.UserId, now), ct);
    }
}

internal sealed class ShowCancelledIepValidator : AbstractValidator<ShowCancelledIepCommand>
{
    public ShowCancelledIepValidator() => RuleFor(c => c.IsShown).NotNull();
}

internal sealed class ShowCancelledIepHandler(GuardianViewWrites view) : ICommandHandler<ShowCancelledIepCommand, IepItem>
{
    public Task<Result<IepItem>> HandleAsync(ShowCancelledIepCommand command, CancellationToken ct = default) =>
        view.ChangeAsync(
            command.Id, command.ExpectedVersion,
            i => i.Status != IepStatus.Cancelled ? IepErrors.ShowCancelledOnly : i.GuardianView is null ? IepErrors.GuardianViewNeedsActivation : null,
            (i, now) => i.ShowCancelled(command.IsShown!.Value, now), ct);
}

// ---- what they are told

/// <summary>The parts of an IEP for the guardians, by their names in the catalog, and which edits they see in each.</summary>
internal static class GuardianPart
{
    public const string GoalsAndObjectives = "GoalsAndObjectives";
    public const string Services = "Services";
    public const string Accommodations = "Accommodations";
    public const string Progress = "Progress";
    public const string Placement = "Placement";
    public const string SupportServices = "SupportServices";
    public const string TransitionPlan = nameof(IepSection.TransitionPlan);
    public const string FamilyRole = nameof(IepSection.FamilyRole);
    public const string BehaviourPlan = nameof(IepSection.BehaviourPlan);
    public const string MedicalInformation = "MedicalInformation";
    public const string PresentLevel = "PresentLevel";
    public const string FamilyPriorities = "FamilyPriorities";
    public const string StudentViews = "StudentViews";
    public const string SessionDetailsAndNotes = "SessionDetailsAndNotes";

    /// <summary>The fields of the history that a guardian reads in the part. A change of another one, such as the responsible person, is no news
    /// for them.</summary>
    private static readonly Dictionary<string, string[]> Fields = new()
    {
        [GoalsAndObjectives] = ["objective", "ownText", "status", "measurementType", "unit", "direction", "target", "baseline", "baselineOn"],
        [Services] = ["service", "provider", "sessionsPerWeek", "sessionMinutes", "mode", "startDate", "endDate"],
        [Accommodations] = ["accommodation", "subjects", "note"],
        [Progress] = ["objective", "ownText", "status", "measurementType", "unit", "direction", "target", "minimumAttempts", "baseline"],
        [Placement] = ["placement", "periodsPerWeek", "sharedActivities"],
        [SupportServices] = ["service", "goal", "activities", "startDate", "endDate", "outsideCentre"],
        [TransitionPlan] = ["transitionType", "expectedDate", "action", "dueDate", "done"],
        [FamilyRole] = ["instruction", "contactHow", "contactHowOften", "guidance", "status"],
        [BehaviourPlan] = ["behaviour", "likelyReason", "strategies", "replacementBehaviour", "whatToDo"],
        [PresentLevel] = ["strengths", "needs"],
        [FamilyPriorities] = ["familyPriorities"],
        [StudentViews] = ["studentViews"],
    };

    /// <summary>The guardians read the sessions of the IEP, but for those that are hidden one by one.</summary>
    public static bool ShowsSessions(IndividualPlan iep) => iep.PartsSeenByGuardians.Contains(SessionDetailsAndNotes);

    /// <summary>The parts that the guardians see and in which this edit changed something for them.</summary>
    /// <param name="sections">The optional sections that the edit changed.</param>
    public static IReadOnlyList<string> ChangedBy(
        IepToChange found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, IReadOnlyList<IepSection> sections)
    {
        // What is edited on a Pending objective is not theirs to see. When it is approved it is no longer Pending here.
        if (found.Objective is { IsPending: true })
        {
            return [];
        }

        HashSet<string> touched = [.. sections.Select(s => s.ToString())];
        if (PartOf(kind) is { } part)
        {
            touched.Add(part);
            if (part == GoalsAndObjectives)
            {
                touched.Add(Progress);
            }
        }

        if (kind == IepHistoryKind.ObjectiveStopped && found.Iep.FamilyPractices.Any(p => p.ObjectiveId == found.Objective?.Id))
        {
            touched.Add(FamilyRole);
        }

        // The history does not say what changed in the medications.
        return
        [
            .. found.Iep.PartsSeenByGuardians.Where(
                p => touched.Contains(p) && (p == MedicalInformation || changes.Any(c => Fields[p].Contains(c.Field)))),
        ];
    }

    /// <summary>Whether showing the part gives the guardians something to read. The progress says nothing before an objective has begun.</summary>
    /// <param name="hasSession">The IEP has a session that they read with the part.</param>
    public static bool HasSomethingToShow(IndividualPlan iep, string part, ShownPresentLevel level, bool hasSession) => part switch
    {
        SessionDetailsAndNotes => hasSession,
        MedicalInformation => true,
        Progress => iep.Objectives.Any(o => !o.IsPending && o.Status != IepObjectiveStatus.NotStarted),
        PresentLevel => level.Of(iep).Count > 0,
        FamilyPriorities => iep.FamilyPriorities is not null,
        StudentViews => iep.StudentViews is not null,
        BehaviourPlan => iep.IsWritten(IepSection.BehaviourPlan),
        TransitionPlan => iep.IsWritten(IepSection.TransitionPlan),
        FamilyRole => iep.IsWritten(IepSection.FamilyRole) || iep.HasEntry(IepSection.FamilyRole),
        _ => Fields.ContainsKey(part),
    };

    private static string? PartOf(IepHistoryKind kind) => kind switch
    {
        IepHistoryKind.ObjectiveAdded or IepHistoryKind.ObjectiveChanged or IepHistoryKind.BaselineCorrected or IepHistoryKind.ObjectiveStopped
            or IepHistoryKind.PendingObjectiveApproved or IepHistoryKind.ObjectiveMastered or IepHistoryKind.ObjectiveReopened => GoalsAndObjectives,

        // The services without an end date of their own go along with that of the IEP.
        IepHistoryKind.SessionServiceAdded or IepHistoryKind.SessionServiceChanged or IepHistoryKind.SessionServiceEnded
            or IepHistoryKind.ServiceProviderChanged or IepHistoryKind.EndDateChanged => Services,
        IepHistoryKind.SupportServiceAdded or IepHistoryKind.SupportServiceChanged or IepHistoryKind.SupportServiceEnded => SupportServices,
        IepHistoryKind.AccommodationAdded or IepHistoryKind.AccommodationChanged or IepHistoryKind.AccommodationRemoved => Accommodations,
        IepHistoryKind.PlacementChosen => Placement,
        IepHistoryKind.StaffMedicalNoteChanged or IepHistoryKind.MedicationsChanged => MedicalInformation,
        IepHistoryKind.PresentLevelAdded or IepHistoryKind.PresentLevelChanged => PresentLevel,
        IepHistoryKind.FamilyPrioritiesChanged => FamilyPriorities,
        IepHistoryKind.StudentViewsChanged => StudentViews,
        _ => null,
    };
}

/// <summary>Tells the guardians that there is something new in what they see. Not when all of it was hidden again by now, and not again on the
/// same day while they have not read the last message about the page.</summary>
internal sealed class IepNewsForGuardiansNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<IepVisiblePartsChanged>
{
    public async Task HandleAsync(IepVisiblePartsChanged e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Ieps.AsNoTracking().SingleOrDefaultAsync(i => i.Id == e.IepId, ct) is { } iep && iep.PartsSeenByGuardians.Intersect(e.Parts).Any()
            && (e.SessionId is not { } sessionId || await db.Sessions.Where(Session.ReadByGuardians).AnyAsync(s => s.Id == sessionId, ct)))
        {
            await messages.ToGuardiansAsync(e.StudentId, NotificationTemplateKeys.IepNewsToRead, e.By, unlessUnread: true, ct);
        }
    }
}
