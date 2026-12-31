using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Education.Contracts.Operations;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Enrolments;
using Students.Contracts.Lists;
using Students.Contracts.Scores;
using Students.Domain;
using Students.Domain.Scores;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Scores;

internal sealed class ListScoreSheetSubjectsHandler(ScoreSheets sheets, BuildingBlocks.Scope.IScopeContext scope)
    : IQueryHandler<ListScoreSheetSubjectsQuery, IReadOnlyList<ScoreSheetSubject>>
{
    public async Task<Result<IReadOnlyList<ScoreSheetSubject>>> HandleAsync(ListScoreSheetSubjectsQuery query, CancellationToken ct = default)
    {
        if (await sheets.GroupTermAsync(query.GroupId, query.TermId, ct) is not var (group, term, enrolments))
        {
            return StudentsErrors.SheetNotFound;
        }

        bool seesAll = await scope.CanAccessBranchAsync(group.BranchId, Contracts.StudentsPermissions.ScoresView, ct)
            || await sheets.CanApproveAsync(group.BranchId, ct);
        List<ScoreSheetSubject> result = [];
        HashSet<Guid>? enterable = await sheets.EnterableAsync(group.BranchId, group.Id, term.Id, ct);
        foreach (GradeSubjectScale scale in await sheets.SubjectsAsync(group, term, enrolments, ct))
        {
            bool canEnter = enterable is null || enterable.Contains(scale.GradeSubjectId);
            if (canEnter || seesAll)
            {
                result.Add(new ScoreSheetSubject(ScoreSheets.Info(scale), canEnter));
            }
        }

        if (result.Count == 0 && !seesAll)
        {
            return StudentsErrors.SheetNotFound;
        }

        return result;
    }
}

internal sealed class GetScoreSheetHandler(ScoreSheets sheets) : IQueryHandler<GetScoreSheetQuery, ScoreSheet>
{
    public async Task<Result<ScoreSheet>> HandleAsync(GetScoreSheetQuery query, CancellationToken ct = default)
    {
        Result<SheetContext> loaded = await sheets.LoadAsync(query.GroupId, query.TermId, query.GradeSubjectId, ct);
        if (!loaded.IsSuccess)
        {
            return loaded.Error;
        }

        SheetContext c = loaded.Value!;
        if (c.IsLevels && query.Period is not (>= 1 and <= SubjectTermLevel.MaxPeriods))
        {
            return StudentsErrors.PeriodRequired;
        }

        return await sheets.SheetAsync(c, query.Period, ct);
    }
}

internal sealed class SaveScoreSheetHandler(StudentsDbContext db, ScoreSheets sheets, EnrolmentReads enrolments, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<SaveScoreSheetCommand, ScoreSheet>
{
    public async Task<Result<ScoreSheet>> HandleAsync(SaveScoreSheetCommand command, CancellationToken ct = default)
    {
        await sheets.KeepYearAsync(command.GroupId, ct);
        await enrolments.KeepEnrolmentsAsync([.. command.Entries.Select(e => e.EnrolmentId).Distinct()], ct);
        Result<SheetContext> loaded = await sheets.LoadAsync(command.GroupId, command.TermId, command.GradeSubjectId, ct);
        if (!loaded.IsSuccess)
        {
            return loaded.Error;
        }

        SheetContext c = loaded.Value!;
        if (!c.CanEnter && !c.CanApprove)
        {
            return StudentsErrors.ScoresNotAllowed;
        }

        if (!c.YearOpen)
        {
            return StudentsErrors.YearClosed;
        }

        if (c.IsLevels && command.Period is not (>= 1 and <= SubjectTermLevel.MaxPeriods))
        {
            return StudentsErrors.PeriodRequired;
        }

        if (!c.IsLevels && c.Components.Count == 0)
        {
            return StudentsErrors.NoComponents;
        }

        HashSet<Guid> levels = c.IsLevels ? [.. await db.MasteryLevels.Select(l => l.Id).ToListAsync(ct)] : [];
        if (Validate(c, command.Entries, levels) is { } invalid)
        {
            return invalid;
        }

        Guid[] enrolmentIds = [.. c.Enrolments.Select(e => e.Id)];
        DateTimeOffset now = clock.GetUtcNow();
        if (c.IsLevels)
        {
            List<SubjectTermLevel> existing = await db.TermLevels.Where(s => enrolmentIds.Contains(s.EnrolmentId)
                && s.GradeSubjectId == c.Scale.GradeSubjectId && s.TermId == c.Term.Id && s.Period == command.Period).ToListAsync(ct);
            foreach (ScoreEntry entry in command.Entries)
            {
                SubjectTermLevel? row = existing.SingleOrDefault(s => s.EnrolmentId == entry.EnrolmentId);
                if (row is null)
                {
                    if (entry.MasteryLevelId is null)
                    {
                        continue;
                    }

                    row = SubjectTermLevel.Create(entry.EnrolmentId, c.Enrolments.Single(e => e.Id == entry.EnrolmentId).StudentId, c.Scale.GradeSubjectId,
                        c.Term.Id, command.Period!.Value);
                    db.TermLevels.Add(row);
                }

                if (!MayChange(c, row.Status, row.MasteryLevelId != entry.MasteryLevelId))
                {
                    return StudentsErrors.ScoresNotAllowed;
                }

                row.Set(entry.MasteryLevelId, currentUser.UserId, now);
            }
        }
        else
        {
            List<SubjectScore> existing = await db.Scores.Where(s => enrolmentIds.Contains(s.EnrolmentId)
                && s.GradeSubjectId == c.Scale.GradeSubjectId && s.TermId == c.Term.Id).ToListAsync(ct);
            foreach (ScoreEntry entry in command.Entries)
            {
                SubjectScore? row = existing.SingleOrDefault(s => s.EnrolmentId == entry.EnrolmentId && s.ComponentId == entry.ComponentId);
                if (row is null)
                {
                    if (entry.Mark is null && !entry.IsAbsent && !entry.IsExempt)
                    {
                        continue;
                    }

                    row = SubjectScore.Create(entry.EnrolmentId, c.Enrolments.Single(e => e.Id == entry.EnrolmentId).StudentId, c.Scale.GradeSubjectId,
                        entry.ComponentId!.Value, c.Term.Id);
                    db.Scores.Add(row);
                }

                bool changes = row.Mark != (entry.IsAbsent || entry.IsExempt ? null : entry.Mark) || row.IsAbsent != entry.IsAbsent || row.IsExempt != entry.IsExempt;
                if (!MayChange(c, row.Status, changes))
                {
                    return StudentsErrors.ScoresNotAllowed;
                }

                row.Set(entry.Mark, entry.IsAbsent, entry.IsExempt, currentUser.UserId, now);
            }
        }

        await db.SaveChangesAsync(ct);
        return await sheets.SheetAsync(c, command.Period, ct);
    }

    /// <summary>Enterers change entries before approval; an approved entry changes only with <c>results.approve</c>.</summary>
    private static bool MayChange(SheetContext c, ScoreStatus status, bool changes) =>
        !changes || (status == ScoreStatus.Approved ? c.CanApprove : c.CanEnter);

    private static ValidationError? Validate(SheetContext c, IReadOnlyList<ScoreEntry> entries, HashSet<Guid> levels)
    {
        List<FieldError> errors = [];
        HashSet<Guid> enrolments = [.. c.Enrolments.Select(e => e.Id)];
        for (int i = 0; i < entries.Count; i++)
        {
            ScoreEntry e = entries[i];
            if (!enrolments.Contains(e.EnrolmentId))
            {
                errors.Add(new($"entries[{i}].enrolmentId", "students.scores.enrolment_invalid", "The student is not on this sheet."));
                continue;
            }

            if (c.IsLevels)
            {
                if (e.MasteryLevelId is { } level && !levels.Contains(level))
                {
                    errors.Add(new($"entries[{i}].masteryLevelId", "validation.invalid", "Choose a mastery level."));
                }

                continue;
            }

            if (c.Components.SingleOrDefault(x => x.Id == e.ComponentId) is not { } component)
            {
                errors.Add(new($"entries[{i}].componentId", "students.scores.component_invalid", "Choose a component of this term."));
                continue;
            }

            if (e.IsAbsent && e.IsExempt)
            {
                errors.Add(new($"entries[{i}].isExempt", "validation.invalid", "A mark is absent or exempt, not both."));
            }

            if (e.Mark is { } mark && (mark < 0 || mark > component.MaxMark || decimal.Round(mark, 2) != mark))
            {
                errors.Add(new($"entries[{i}].mark", "students.scores.mark_out_of_range", $"Between 0 and {component.MaxMark}, at most 2 decimals."));
            }
        }

        return errors.Count > 0 ? new ValidationError(errors) : null;
    }
}

internal sealed class SaveScoreSheetValidator : AbstractValidator<SaveScoreSheetCommand>
{
    public SaveScoreSheetValidator() => RuleFor(c => c.Entries).NotNull();
}

internal sealed class ScoreSheetActionHandler(StudentsDbContext db, ScoreSheets sheets, EnrolmentReads enrolments, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ScoreSheetActionCommand, ScoreSheet>
{
    public async Task<Result<ScoreSheet>> HandleAsync(ScoreSheetActionCommand command, CancellationToken ct = default)
    {
        await enrolments.KeepStudentsOfAsync(await db.Enrolments.Where(e => e.GroupId == command.GroupId).Select(e => e.Id).ToArrayAsync(ct), ct);
        Result<SheetContext> loaded = await sheets.LoadAsync(command.GroupId, command.TermId, command.GradeSubjectId, ct);
        if (!loaded.IsSuccess)
        {
            return loaded.Error;
        }

        SheetContext c = loaded.Value!;
        bool allowed = command.Action == ScoreSheetAction.Submit ? c.CanEnter : c.CanApprove;
        if (!allowed)
        {
            return StudentsErrors.ScoresNotAllowed;
        }

        if (c.IsLevels && command.Period is not (>= 1 and <= SubjectTermLevel.MaxPeriods))
        {
            return StudentsErrors.PeriodRequired;
        }

        Guid[] enrolmentIds = [.. c.Enrolments.Select(e => e.Id)];
        List<ScoreEntryBase> entries = c.IsLevels
            ? [.. await db.TermLevels.Where(s => enrolmentIds.Contains(s.EnrolmentId) && s.GradeSubjectId == c.Scale.GradeSubjectId
                && s.TermId == c.Term.Id && s.Period == command.Period && s.MasteryLevelId != null).ToListAsync(ct)]
            : [.. await db.Scores.Where(s => enrolmentIds.Contains(s.EnrolmentId) && s.GradeSubjectId == c.Scale.GradeSubjectId
                && s.TermId == c.Term.Id && (s.Mark != null || s.IsAbsent || s.IsExempt)).ToListAsync(ct)];

        DateTimeOffset now = clock.GetUtcNow();
        HashSet<Guid> published = [];
        foreach (ScoreEntryBase entry in entries)
        {
            switch (command.Action)
            {
                case ScoreSheetAction.Submit:
                    entry.Submit();
                    break;
                case ScoreSheetAction.Approve:
                    entry.Approve(currentUser.UserId, now);
                    break;
                case ScoreSheetAction.Publish:
                    if (entry.Publish(now))
                    {
                        published.Add(entry.StudentId);
                    }

                    break;
            }
        }

        foreach (Guid student in published)
        {
            db.Outbox().Enqueue(new TermResultPublished(Guid.CreateVersion7(), now, student, c.Term.Id, c.Scale.GradeSubjectId));
        }

        await db.SaveChangesAsync(ct);
        return await sheets.SheetAsync(c, command.Period, ct);
    }
}

internal sealed class ListMasteryLevelsHandler(StudentsDbContext db) : IQueryHandler<ListMasteryLevelsQuery, IReadOnlyList<MasteryLevelItem>>
{
    public async Task<Result<IReadOnlyList<MasteryLevelItem>>> HandleAsync(ListMasteryLevelsQuery query, CancellationToken ct = default) =>
        await db.MasteryLevels.AsNoTracking().OrderBy(l => l.Sequence)
            .Select(l => new MasteryLevelItem(l.Id, l.Code, l.NameAr, l.NameEn, l.MinPercent)).ToListAsync(ct);
}

internal sealed class ListGeneralGradesHandler(StudentsDbContext db) : IQueryHandler<ListGeneralGradesQuery, IReadOnlyList<GeneralGradeItem>>
{
    public async Task<Result<IReadOnlyList<GeneralGradeItem>>> HandleAsync(ListGeneralGradesQuery query, CancellationToken ct = default) =>
        await db.GeneralGrades.AsNoTracking().OrderBy(l => l.Sequence)
            .Select(l => new GeneralGradeItem(l.Id, l.Code, l.NameAr, l.NameEn, l.MinPercent, l.Points)).ToListAsync(ct);
}
