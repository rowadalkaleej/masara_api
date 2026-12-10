using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Catalog.Contracts;
using Diagnosis.Application.Features.Records;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Evaluations;
using Diagnosis.Domain;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Evaluations;

internal sealed class ListEvaluationsHandler(DiagnosisDbContext db, DiagnosisAccess access) : IQueryHandler<ListEvaluationsQuery, IReadOnlyList<EvaluationListItem>>
{
    public async Task<Result<IReadOnlyList<EvaluationListItem>>> HandleAsync(ListEvaluationsQuery query, CancellationToken ct = default)
    {
        if (await access.StudentAsync(query.StudentId, ct) is not { } student || !(student.Rights.CanViewEvaluations || student.Rights.CanFill))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        List<Evaluation> list = await db.Evaluations.AsNoTracking().Include(e => e.Sections).Include(e => e.Items)
            .Where(e => e.StudentId == query.StudentId).OrderByDescending(e => e.StartedAt).ToListAsync(ct);
        return list.Where(e => student.Rights.CanViewEvaluations || e.Sections.Any(s => s.AssigneeId == access.UserId)).Select(EvaluationReads.ToListItem).ToList();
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

        if (!Enums.TryParse(command.Type, out EvaluationType type) || (command.Reason?.Length ?? 0) > 1000)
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
internal sealed class AddEvaluationItemHandler(DiagnosisDbContext db, EvaluationReads reads, ICatalogReader catalog)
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

        if (!Enums.TryParse(command.Discipline, out Discipline discipline) || !Enums.TryParse(command.Respondent, out Respondent respondent))
        {
            return DiagnosisErrors.MetricInvalid;
        }

        if (await catalog.GetSkillsAsync([command.SkillId], ct) is not [{ IsActive: true } skill])
        {
            return DiagnosisErrors.MetricSkillInvalid;
        }

        CatalogScale? scale = null;
        if (command.ScaleId is { } scaleId)
        {
            if (await catalog.GetScalesAsync([scaleId], ct) is not [{ IsActive: true } found] || command.Threshold is not null)
            {
                return DiagnosisErrors.MetricScaleInvalid;
            }

            scale = found;
        }
        else if (command.Threshold is null)
        {
            return DiagnosisErrors.MetricScaleInvalid;
        }

        int sectionsBefore = scope.Evaluation.Sections.Count;
        EvaluationItem? item = scope.Evaluation.AddItem(EvaluationWrites.Source(
            skill, scale, command.Threshold, command.HigherIsBetter, respondent, true, false, [], discipline, command.SubjectId));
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

        Evaluation.RemoveItem(item, command.Reason);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

internal sealed class AssignSectionHandler(DiagnosisDbContext db, EvaluationReads reads, IUserDirectory users, TimeProvider clock)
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

        if (command.AssigneeId is { } user && !await AddCareTeamMemberHandler.IsStaffAsync(users, scope.Student.BranchId, user, ct))
        {
            return DiagnosisErrors.MemberInvalid;
        }

        section.Assign(command.AssigneeId);
        if (command.AssigneeId is { } assignee)
        {
            db.Outbox().Enqueue(new EvaluationSectionAssigned(Guid.CreateVersion7(), clock.GetUtcNow(), scope.Evaluation.Id, scope.Evaluation.StudentId, assignee,
                section.Discipline.ToString()));
        }

        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

/// <summary>Saves a section's answers and texts as a draft (E4: only until the section is submitted).</summary>
internal sealed class SaveSectionHandler(DiagnosisDbContext db, EvaluationReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<SaveSectionCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(SaveSectionCommand command, CancellationToken ct = default)
    {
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

            if (!Enums.TryParse(input.ResultState, out ResultState state) || !item.Fits(state, input.Level, input.Number)
                || (input.Note?.Length ?? 0) > EvaluationItem.NoteMaxLength)
            {
                return DiagnosisErrors.AnswerInvalid;
            }

            item.AnswerStaff(new Answer(state, input.Level, input.Number, string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), access.UserId, now));
        }

        section.SetTexts(command.Strengths, command.Weaknesses);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(scope, ct);
    }
}

/// <summary>Submits a section (every required staff item answered). Empty strengths and weaknesses are filled from the
/// ratings: the top level makes a strength, below mastery a weakness. The last section submits the evaluation.</summary>
internal sealed class SubmitSectionHandler(DiagnosisDbContext db, EvaluationReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<SubmitSectionCommand, EvaluationDetails>
{
    public async Task<Result<EvaluationDetails>> HandleAsync(SubmitSectionCommand command, CancellationToken ct = default)
    {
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
        string? strengths = section.Strengths ?? Join(items.Where(i => i.Levels.Count > 0 && i.Staff!.Level == i.Levels.Max(l => l.Value)));
        string? weaknesses = section.Weaknesses ?? Join(items.Where(i => i.AtMastery(i.Staff) == false));
        section.SetTexts(strengths, weaknesses);

        DateTimeOffset now = clock.GetUtcNow();
        if (e.SubmitSection(section, access.UserId, now))
        {
            db.Outbox().Enqueue(new EvaluationSubmitted(Guid.CreateVersion7(), now, e.Id, e.StudentId, e.StartedBy));
        }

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
internal sealed class ReturnSectionHandler(DiagnosisDbContext db, EvaluationReads reads, TimeProvider clock) : ICommandHandler<ReturnSectionCommand, EvaluationDetails>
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
            db.Outbox().Enqueue(new EvaluationSectionReturned(Guid.CreateVersion7(), clock.GetUtcNow(), scope.Evaluation.Id, scope.Evaluation.StudentId, assignee,
                section.Discipline.ToString(), command.Reason.Trim()));
        }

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
        db.Outbox().Enqueue(new EvaluationApproved(Guid.CreateVersion7(), now, e.Id, e.StudentId, e.BranchId, e.Type.ToString(), visibility.ToString()));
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

/// <summary>Previous → now per metric and the share at mastery per heading (A8).</summary>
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
        List<ComparisonRow> rows = [];
        foreach (EvaluationItem i in e.Items.Where(i => i.IsActive).OrderBy(i => i.HeadingNameEn).ThenBy(i => i.Sequence))
        {
            EvaluationItem? p = previous.GetValueOrDefault(i.SkillId);
            rows.Add(new ComparisonRow(i.SkillId, i.NameAr, i.NameEn, i.HeadingId, i.HeadingNameAr, i.HeadingNameEn, p?.Staff?.Level, p?.Staff?.Number,
                p?.AtMastery(p.Staff), i.Staff?.Level, i.Staff?.Number, i.AtMastery(i.Staff)));
        }

        List<HeadingShare> headings =
        [
            .. rows.GroupBy(r => r.HeadingId).Select(g => new HeadingShare(g.Key, g.First().HeadingNameAr, g.First().HeadingNameEn, g.Count(),
                g.Count(r => r.PreviousAtMastery == true), g.Count(r => r.AtMastery == true))),
        ];
        return new EvaluationComparison(e.Id, e.PreviousEvaluationId, rows, headings);
    }
}

internal sealed class MyEvaluationTasksHandler(DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory students)
    : IQueryHandler<MyEvaluationTasksQuery, IReadOnlyList<EvaluationTask>>
{
    public async Task<Result<IReadOnlyList<EvaluationTask>>> HandleAsync(MyEvaluationTasksQuery query, CancellationToken ct = default)
    {
        if (access.UserId is not { } me)
        {
            return Result.Success<IReadOnlyList<EvaluationTask>>([]);
        }

        List<Evaluation> open = await db.Evaluations.AsNoTracking().Include(e => e.Sections).Include(e => e.Items)
            .Where(e => e.Status == EvaluationStatus.InProgress && e.Sections.Any(s => s.AssigneeId == me && s.Status != SectionStatus.Submitted))
            .OrderBy(e => e.StartedAt).Take(200).ToListAsync(ct);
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
                tasks.Add(new EvaluationTask(e.Id, section.Id, e.StudentId, s.StudentNumber, s.FullNameAr, s.FullNameEn, e.Type.ToString(), section.Discipline.ToString(),
                    section.Status.ToString(), items.Count, items.Count(i => i.Staff is not null || i.Respondent == Respondent.Parent), e.StartedAt));
            }
        }

        return tasks;
    }
}
