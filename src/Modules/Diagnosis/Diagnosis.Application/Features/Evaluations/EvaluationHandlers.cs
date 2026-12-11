using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Catalog.Contracts;
using Diagnosis.Application.Features.Lookups;
using Diagnosis.Application.Features.Records;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Evaluations;
using Diagnosis.Domain;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Infrastructure.Persistence;
using Education.Contracts;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Evaluations;

internal sealed class ListEvaluationsHandler(DiagnosisDbContext db, DiagnosisAccess access, LookupReads lookups) : IQueryHandler<ListEvaluationsQuery, IReadOnlyList<EvaluationListItem>>
{
    public async Task<Result<IReadOnlyList<EvaluationListItem>>> HandleAsync(ListEvaluationsQuery query, CancellationToken ct = default)
    {
        if (await access.StudentAsync(query.StudentId, ct) is not { } student || !(student.Rights.CanViewEvaluations || student.Rights.CanFill))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        // Counts only: the items without their answers and sources.
        List<Evaluation> list = await db.Evaluations.AsNoTracking().IgnoreAutoIncludes().Include(e => e.Sections).Include(e => e.Items).AsSplitQuery()
            .Where(e => e.StudentId == query.StudentId).OrderByDescending(e => e.StartedAt).ToListAsync(ct);
        Dictionary<Guid, EvaluationType> types = await lookups.TypesAsync(ct);
        return list.Where(e => student.Rights.CanViewEvaluations || e.Sections.Any(s => s.AssigneeId == access.UserId))
            .Select(e => EvaluationReads.ToListItem(e, types[e.TypeId])).ToList();
    }
}

internal sealed class GetEvaluationHandler(EvaluationReads reads) : IQueryHandler<GetEvaluationQuery, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(GetEvaluationQuery query, CancellationToken ct = default) =>
        await reads.FindAsync(query.Id, ct) is { } scope ? await reads.DetailsAsync(scope, ct) : DiagnosisErrors.EvaluationNotFound;
}

internal sealed class StartEvaluationHandler(DiagnosisDbContext db, DiagnosisAccess access, EvaluationReads reads, EvaluationWrites writes)
    : ICommandHandler<StartEvaluationCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(StartEvaluationCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManageEvaluations: true } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await db.EvaluationTypes.AsNoTracking().SingleOrDefaultAsync(t => t.Id == command.TypeId, ct) is not { } type || (command.Reason?.Length ?? 0) > 1000)
        {
            return DiagnosisErrors.EvaluationTypeInvalid;
        }

        Result<Evaluation> started = await writes.StartAsync(student.StudentId, student.BranchId, type, command.Reason, access.UserId, ct);
        if (started.IsFailure)
        {
            return started.Error;
        }

        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(new EvaluationScope(started.Value!, student), ct);
    }
}

/// <summary>The supervisor adds a metric of the bank to a running evaluation (R6).</summary>
internal sealed class AddEvaluationItemHandler(DiagnosisDbContext db, EvaluationReads reads, ICatalogReader catalog, LookupReads lookups, IEducationDirectory education)
    : ICommandHandler<AddEvaluationItemCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(AddEvaluationItemCommand command, CancellationToken ct = default)
    {
        if (await reads.FindAsync(command.Id, ct) is not { Student.Rights.CanManageEvaluations: true } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (scope.Evaluation.Status != EvaluationStatus.InProgress && scope.Evaluation.Status != EvaluationStatus.Submitted)
        {
            return DiagnosisErrors.EvaluationLocked;
        }

        if (!Enums.TryParse(command.Respondent, out Respondent respondent))
        {
            return DiagnosisErrors.MetricInvalid;
        }

        if (await catalog.GetSkillsAsync([command.SkillId], ct) is not [{ IsActive: true } skill])
        {
            return DiagnosisErrors.MetricSkillInvalid;
        }

        if (!Metrics.SetMetricsHandler.MeasureValid(command.Unit, command.Threshold))
        {
            return DiagnosisErrors.MetricScaleInvalid;
        }

        Dictionary<Guid, Guid> defaults = await lookups.DomainDefaultsAsync(ct);
        Guid? disciplineId = command.DisciplineId ?? (skill.DomainId is { } domain && defaults.TryGetValue(domain, out Guid d) ? d : null);
        if (disciplineId is null)
        {
            return DiagnosisErrors.DisciplineMissing;
        }

        if (!(await lookups.DisciplinesAsync(ct)).TryGetValue(disciplineId.Value, out Discipline? discipline) || !discipline.IsActive)
        {
            return DiagnosisErrors.DisciplineInactive;
        }

        // Review finding 9: a subject sent for a subject discipline must exist.
        if (discipline.NeedsSubject && command.SubjectId is { } subjectId && !await education.SubjectExistsAsync(subjectId, ct))
        {
            return DiagnosisErrors.SubjectInvalid;
        }

        int sectionsBefore = scope.Evaluation.Sections.Count;
        EvaluationItem? item = scope.Evaluation.AddItem(EvaluationWrites.Source(
            skill, command.Unit?.Trim(), command.Threshold, command.HigherIsBetter, respondent, true, false, [], discipline, command.SubjectId));
        if (item is null)
        {
            return DiagnosisErrors.ItemDuplicate;
        }

        if (scope.Evaluation.Sections.Count > sectionsBefore)
        {
            db.Sections.Add(scope.Evaluation.Sections[^1]);
        }

        db.Items.Add(item);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

internal sealed class RemoveEvaluationItemHandler(DiagnosisDbContext db, EvaluationReads reads) : ICommandHandler<RemoveEvaluationItemCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(RemoveEvaluationItemCommand command, CancellationToken ct = default)
    {
        if (await reads.FindAsync(command.Id, ct) is not { Student.Rights.CanManageEvaluations: true } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (scope.Evaluation.Status != EvaluationStatus.InProgress)
        {
            return DiagnosisErrors.EvaluationLocked;
        }

        if (scope.Evaluation.Items.SingleOrDefault(i => i.Id == command.ItemId && i.IsActive) is not { } item)
        {
            return DiagnosisErrors.ItemNotFound;
        }

        // E4: a submitted section changes only after it is returned.
        if (scope.Evaluation.Sections.Single(s => s.Id == item.SectionId).Status == SectionStatus.Submitted)
        {
            return DiagnosisErrors.SectionSubmitted;
        }

        if ((command.Reason?.Length ?? 0) > 1000)
        {
            return DiagnosisErrors.ReasonRequired;
        }

        Evaluation.RemoveItem(item, command.Reason);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

internal sealed class AssignSectionHandler(DiagnosisDbContext db, EvaluationReads reads, IUserDirectory users, LookupReads lookups, TimeProvider clock)
    : ICommandHandler<AssignSectionCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(AssignSectionCommand command, CancellationToken ct = default)
    {
        if (await reads.FindAsync(command.Id, ct) is not { Student.Rights.CanManageEvaluations: true } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (scope.Evaluation.IsLocked)
        {
            return DiagnosisErrors.EvaluationLocked;
        }

        if (scope.Evaluation.Sections.SingleOrDefault(s => s.Id == command.SectionId) is not { } section)
        {
            return DiagnosisErrors.SectionNotFound;
        }

        if (command.AssigneeId is { } user && !await CanFillAsync(users, scope.Student.BranchId, user, ct))
        {
            return DiagnosisErrors.MemberInvalid;
        }

        section.Assign(command.AssigneeId);
        if (command.AssigneeId is { } assignee)
        {
            Discipline d = (await lookups.DisciplinesAsync(ct))[section.DisciplineId];
            db.Outbox().Enqueue(new EvaluationSectionAssigned(Guid.CreateVersion7(), clock.GetUtcNow(), scope.Evaluation.Id, scope.Evaluation.StudentId, assignee,
                d.NameAr, d.NameEn));
        }

        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }

    /// <summary>Staff of the branch who may fill evaluation sections there (fill, manage or approve through a role in the
    /// branch); anyone else would only get a notification about a student they cannot open.</summary>
    private static async Task<bool> CanFillAsync(IUserDirectory users, Guid branchId, Guid userId, CancellationToken ct)
    {
        if (!await AddCareTeamMemberHandler.IsStaffAsync(users, branchId, userId, ct))
        {
            return false;
        }

        foreach (string permission in (string[])[DiagnosisPermissions.EvaluationsFill, DiagnosisPermissions.EvaluationsManage, DiagnosisPermissions.EvaluationsApprove])
        {
            if ((await users.FilterBranchHoldersAsync(branchId, permission, [userId], ct)).Count > 0)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Saves a section's answers and texts as a draft (E4: only until the section is submitted).</summary>
internal sealed class SaveSectionHandler(DiagnosisDbContext db, EvaluationReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<SaveSectionCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(SaveSectionCommand command, CancellationToken ct = default)
    {
        await EvaluationReads.LockAsync(db, command.Id, ct);
        if (await reads.FindAsync(command.Id, ct) is not { } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (scope.Evaluation.Status != EvaluationStatus.InProgress)
        {
            return DiagnosisErrors.EvaluationLocked;
        }

        if (scope.Evaluation.Sections.SingleOrDefault(s => s.Id == command.SectionId) is not { } section)
        {
            return DiagnosisErrors.SectionNotFound;
        }

        if (!reads.CanFill(section, scope.Student))
        {
            return DiagnosisErrors.NotAssignee;
        }

        if (section.Status == SectionStatus.Submitted)
        {
            return DiagnosisErrors.SectionSubmitted;
        }

        if ((command.Strengths?.Length ?? 0) > Evaluation.TextMaxLength || (command.Weaknesses?.Length ?? 0) > Evaluation.TextMaxLength)
        {
            return DiagnosisErrors.AnswerInvalid;
        }

        DateTimeOffset now = clock.GetUtcNow();
        foreach (AnswerInput input in command.Answers)
        {
            if (scope.Evaluation.Items.SingleOrDefault(i => i.Id == input.ItemId && i.IsActive && i.SectionId == section.Id) is not { } item
                || item.Respondent == Respondent.Parent)
            {
                return DiagnosisErrors.ItemNotFound;
            }

            if (input.ResultState is null)
            {
                item.AnswerStaff(null);
                continue;
            }

            if (!Enums.TryParse(input.ResultState, out ResultState state) || !item.Fits(state, input.Score, input.Number)
                || (input.Note?.Length ?? 0) > EvaluationItem.NoteMaxLength)
            {
                return DiagnosisErrors.AnswerInvalid;
            }

            item.AnswerStaff(new Answer(state, input.Score, input.Number, string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), access.UserId, now));
        }

        section.SetTexts(command.Strengths, command.Weaknesses);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

/// <summary>Submits a section (every required staff item answered). Empty strengths and weaknesses are filled from the
/// scores: 10 makes a strength, below the weak-point line a weakness. The last section submits the evaluation.</summary>
internal sealed class SubmitSectionHandler(DiagnosisDbContext db, EvaluationReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<SubmitSectionCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(SubmitSectionCommand command, CancellationToken ct = default)
    {
        await EvaluationReads.LockAsync(db, command.Id, ct);
        if (await reads.FindAsync(command.Id, ct) is not { } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        Evaluation e = scope.Evaluation;
        if (e.Status != EvaluationStatus.InProgress)
        {
            return DiagnosisErrors.EvaluationLocked;
        }

        if (e.Sections.SingleOrDefault(s => s.Id == command.SectionId) is not { } section)
        {
            return DiagnosisErrors.SectionNotFound;
        }

        if (!reads.CanFill(section, scope.Student))
        {
            return DiagnosisErrors.NotAssignee;
        }

        if (section.Status == SectionStatus.Submitted)
        {
            return DiagnosisErrors.SectionSubmitted;
        }

        if (!e.SectionComplete(section))
        {
            return DiagnosisErrors.SectionIncomplete;
        }

        List<EvaluationItem> items = [.. e.Items.Where(i => i.IsActive && i.SectionId == section.Id && i.Staff is { State: ResultState.Scored })];
        string? strengths = section.Strengths ?? Join(items.Where(i => !i.IsQuantity && i.Staff!.Score == RatingLevel.Highest));
        string? weaknesses = section.Weaknesses ?? Join(items.Where(i => i.Meets(i.Staff, e.WeakBelow) == false));
        section.SetTexts(strengths, weaknesses);

        DateTimeOffset now = clock.GetUtcNow();
        if (e.SubmitSection(section, access.UserId, now))
        {
            db.Outbox().Enqueue(new EvaluationSubmitted(Guid.CreateVersion7(), now, e.Id, e.StudentId, e.StartedBy));
        }

        // Writes the evaluation row too, so two last sections submitted at once conflict instead of both seeing the
        // other still open and leaving the evaluation in progress.
        db.Entry(e).Property(x => x.Status).IsModified = true;
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);

        static string? Join(IEnumerable<EvaluationItem> list)
        {
            string text = string.Join("، ", list.Select(i => i.NameAr));
            return text.Length == 0 ? null : text[..Math.Min(text.Length, Evaluation.TextMaxLength)];
        }
    }
}

/// <summary>E4: the supervisor returns a submitted section with a reason; only that section reopens.</summary>
internal sealed class ReturnSectionHandler(DiagnosisDbContext db, EvaluationReads reads, LookupReads lookups, TimeProvider clock) : ICommandHandler<ReturnSectionCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(ReturnSectionCommand command, CancellationToken ct = default)
    {
        if (await reads.FindAsync(command.Id, ct) is not { Student.Rights.CanManageEvaluations: true } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (scope.Evaluation.IsLocked)
        {
            return DiagnosisErrors.EvaluationLocked;
        }

        if (scope.Evaluation.Sections.SingleOrDefault(s => s.Id == command.SectionId) is not { } section)
        {
            return DiagnosisErrors.SectionNotFound;
        }

        if (section.Status != SectionStatus.Submitted)
        {
            return DiagnosisErrors.SectionNotSubmitted;
        }

        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Length > 1000)
        {
            return DiagnosisErrors.ReasonRequired;
        }

        scope.Evaluation.ReturnSection(section, command.Reason.Trim());
        if (section.AssigneeId is { } assignee)
        {
            Discipline d = (await lookups.DisciplinesAsync(ct))[section.DisciplineId];
            db.Outbox().Enqueue(new EvaluationSectionReturned(Guid.CreateVersion7(), clock.GetUtcNow(), scope.Evaluation.Id, scope.Evaluation.StudentId, assignee,
                d.NameAr, d.NameEn, command.Reason.Trim()));
        }

        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

/// <summary>Q2: the supervisor moves this evaluation's weak-point line before approving it.</summary>
internal sealed class SetEvaluationWeakBelowHandler(DiagnosisDbContext db, EvaluationReads reads) : ICommandHandler<SetEvaluationWeakBelowCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(SetEvaluationWeakBelowCommand command, CancellationToken ct = default)
    {
        if (await reads.FindAsync(command.Id, ct) is not { Student.Rights.CanApprove: true } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (scope.Evaluation.IsLocked)
        {
            return DiagnosisErrors.EvaluationLocked;
        }

        if (!RatingSettings.Valid(command.WeakBelow))
        {
            return DiagnosisErrors.WeakBelowInvalid;
        }

        scope.Evaluation.SetWeakBelow(command.WeakBelow);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

/// <summary>R7: the supervisor's decision on each weak point (Add to IEP, Monitor, No action), after every section
/// is submitted.</summary>
internal sealed class SetDecisionsHandler(DiagnosisDbContext db, EvaluationReads reads) : ICommandHandler<SetDecisionsCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(SetDecisionsCommand command, CancellationToken ct = default)
    {
        if (await reads.FindAsync(command.Id, ct) is not { Student.Rights.CanApprove: true } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (scope.Evaluation.Status != EvaluationStatus.Submitted)
        {
            return DiagnosisErrors.NotSubmitted;
        }

        if (command.ExpectedVersion is { } v && v != scope.Evaluation.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        foreach (DecisionInput input in command.Decisions)
        {
            if (scope.Evaluation.Items.SingleOrDefault(i => i.Id == input.ItemId && i.IsActive && i.IsWeak) is not { } item
                || !Enums.TryParse(input.Decision, out WeakPointDecision decision) || input.Priority is < 1 or > 9
                || (input.Note?.Length ?? 0) > EvaluationItem.NoteMaxLength)
            {
                return DiagnosisErrors.DecisionInvalid;
            }

            item.Decide(decision, input.Priority, input.Note);
        }

        if (command.Summary is not null)
        {
            if (command.Summary.Length > Evaluation.TextMaxLength)
            {
                return DiagnosisErrors.DecisionInvalid;
            }

            scope.Evaluation.SetSummary(command.Summary);
        }

        // Decisions are item rows: write the evaluation row as well so its version moves and a stale approval fails.
        db.Entry(scope.Evaluation).Property(x => x.Status).IsModified = true;
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

internal sealed class ApproveEvaluationHandler(DiagnosisDbContext db, EvaluationReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<ApproveEvaluationCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(ApproveEvaluationCommand command, CancellationToken ct = default)
    {
        if (await reads.FindAsync(command.Id, ct) is not { Student.Rights.CanApprove: true } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        Evaluation e = scope.Evaluation;
        if (command.ExpectedVersion is { } v && v != e.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (e.Status != EvaluationStatus.Submitted)
        {
            return DiagnosisErrors.NotSubmitted;
        }

        if (!Enums.TryParse(command.ParentVisibility, out ParentVisibility visibility))
        {
            return DiagnosisErrors.VisibilityInvalid;
        }

        if (!e.AllWeakDecided)
        {
            return DiagnosisErrors.DecisionsMissing;
        }

        if (command.Summary is not null)
        {
            if (command.Summary.Length > Evaluation.TextMaxLength)
            {
                return DiagnosisErrors.DecisionInvalid;
            }

            e.SetSummary(command.Summary);
        }

        DateTimeOffset now = clock.GetUtcNow();
        e.Approve(visibility, access.UserId, now);
        db.Outbox().Enqueue(new EvaluationApproved(Guid.CreateVersion7(), now, e.Id, e.StudentId, e.BranchId, e.Purpose.ToString(), visibility.ToString()));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

internal sealed class CancelEvaluationHandler(DiagnosisDbContext db, EvaluationReads reads, TimeProvider clock) : ICommandHandler<CancelEvaluationCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(CancelEvaluationCommand command, CancellationToken ct = default)
    {
        if (await reads.FindAsync(command.Id, ct) is not { Student.Rights.CanManageEvaluations: true } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (scope.Evaluation.IsLocked)
        {
            return DiagnosisErrors.EvaluationLocked;
        }

        if ((command.Reason?.Length ?? 0) > 1000)
        {
            return DiagnosisErrors.ReasonRequired;
        }

        scope.Evaluation.Cancel(command.Reason, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

/// <summary>Previous → now per metric, and per skill area the share at or above each evaluation's weak-point line and
/// the average score (A8).</summary>
internal sealed class GetComparisonHandler(DiagnosisDbContext db, EvaluationReads reads) : IQueryHandler<GetComparisonQuery, EvaluationComparison>
{
    public async Task<Result<EvaluationComparison>> HandleAsync(GetComparisonQuery query, CancellationToken ct = default)
    {
        if (await reads.FindAsync(query.Id, ct) is not { } scope)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        Evaluation e = scope.Evaluation;
        Dictionary<Guid, EvaluationItem> previous = e.PreviousEvaluationId is { } prev
            ? (await db.Items.AsNoTracking().Where(i => i.EvaluationId == prev && i.IsActive).ToListAsync(ct)).GroupBy(i => i.SkillId).ToDictionary(g => g.Key, g => g.First())
            : [];
        int previousLine = e.PreviousEvaluationId is { } p0
            ? await db.Evaluations.Where(x => x.Id == p0).Select(x => x.WeakBelow).SingleAsync(ct)
            : e.WeakBelow;
        List<ComparisonRow> rows = [];
        foreach (EvaluationItem i in e.Items.Where(i => i.IsActive).OrderBy(i => i.HeadingNameEn).ThenBy(i => i.Sequence))
        {
            EvaluationItem? p = previous.GetValueOrDefault(i.SkillId);
            rows.Add(new ComparisonRow(i.SkillId, i.NameAr, i.NameEn, i.HeadingId, i.HeadingNameAr, i.HeadingNameEn, p?.Staff?.Score, p?.Staff?.Number,
                p?.Meets(p.Staff, previousLine), i.Staff?.Score, i.Staff?.Number, i.Meets(i.Staff, e.WeakBelow)));
        }

        List<HeadingShare> headings =
        [
            .. rows.GroupBy(r => r.HeadingId).Select(g => new HeadingShare(g.Key, g.First().HeadingNameAr, g.First().HeadingNameEn, g.Count(),
                g.Count(r => r.PreviousAtMastery == true), g.Count(r => r.AtMastery == true), Average(g.Select(r => r.PreviousScore)),
                Average(g.Select(r => r.Score)))),
        ];
        return new EvaluationComparison(e.Id, e.PreviousEvaluationId, rows, headings);

        static decimal? Average(IEnumerable<int?> scores)
        {
            List<int> list = [.. scores.Where(s => s is not null).Select(s => s!.Value)];
            return list.Count == 0 ? null : Math.Round((decimal)list.Average(), 1);
        }
    }
}

internal sealed class MyEvaluationTasksHandler(DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory students, LookupReads lookups)
    : IQueryHandler<MyEvaluationTasksQuery, IReadOnlyList<EvaluationTask>>
{
    public async Task<Result<IReadOnlyList<EvaluationTask>>> HandleAsync(MyEvaluationTasksQuery query, CancellationToken ct = default)
    {
        if (access.UserId is not { } me)
        {
            return Result.Success<IReadOnlyList<EvaluationTask>>([]);
        }

        List<Evaluation> open = await db.Evaluations.AsNoTracking().Include(e => e.Sections).Include(e => e.Items).AsSplitQuery()
            .Where(e => e.Status == EvaluationStatus.InProgress && e.Sections.Any(s => s.AssigneeId == me && s.Status != SectionStatus.Submitted))
            .OrderBy(e => e.StartedAt).Take(200).ToListAsync(ct);
        Dictionary<Guid, EvaluationType> types = await lookups.TypesAsync(ct);
        Dictionary<Guid, Discipline> disciplines = await lookups.DisciplinesAsync(ct);
        var people = (await students.GetAsync(open.Select(e => e.StudentId).Distinct(), ct)).ToDictionary(s => s.Id);
        List<EvaluationTask> tasks = [];
        foreach (Evaluation e in open.Where(e => people.ContainsKey(e.StudentId)))
        {
            if (!(await access.RightsAsync(e.StudentId, people[e.StudentId].BranchId, ct)).CanFill)
            {
                continue;
            }

            StudentSummary s = people[e.StudentId];
            foreach (EvaluationSection section in e.Sections.Where(x => x.AssigneeId == me && x.Status != SectionStatus.Submitted))
            {
                List<EvaluationItem> items = [.. e.Items.Where(i => i.IsActive && i.SectionId == section.Id)];
                EvaluationType type = types[e.TypeId];
                Discipline d = disciplines[section.DisciplineId];
                tasks.Add(new EvaluationTask(e.Id, section.Id, e.StudentId, s.StudentNumber, s.FullNameAr, s.FullNameEn, type.NameAr, type.NameEn, d.NameAr, d.NameEn,
                    section.Status.ToString(), items.Count, items.Count(i => i.Staff is not null || i.Respondent == Respondent.Parent), e.StartedAt));
            }
        }

        return tasks;
    }
}
