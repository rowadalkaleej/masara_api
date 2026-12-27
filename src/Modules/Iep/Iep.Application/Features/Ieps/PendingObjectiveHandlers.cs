using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Catalog.Contracts.OwnText;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>The limits are those of an objective in the catalog, which the wording can join. There it is in both languages, but the Head
/// Supervisor can add the other one: here one is enough.</summary>
internal sealed class IepObjectiveWordingValidator : AbstractValidator<IepObjectiveWording>
{
    private const int MaxLength = 2000;

    public IepObjectiveWordingValidator()
    {
        RuleFor(w => w.Performance).Must(IsWritten).WithErrorCode(ValidationErrorCodes.Required).WithMessage("Write what the student does.");
        RuleFor(w => w.Performance!.Ar).MaximumLength(ReferenceDefinition.NameMaxLength).When(w => w.Performance is not null);
        RuleFor(w => w.Performance!.En).MaximumLength(ReferenceDefinition.NameMaxLength).When(w => w.Performance is not null);
        RuleFor(w => w.Condition).Must(IsWritten).WithErrorCode(ValidationErrorCodes.Required).WithMessage("Write in which condition.");
        RuleFor(w => w.Condition!.Ar).MaximumLength(MaxLength).When(w => w.Condition is not null);
        RuleFor(w => w.Condition!.En).MaximumLength(MaxLength).When(w => w.Condition is not null);
        RuleFor(w => w.Criterion).Must(IsWritten).WithErrorCode(ValidationErrorCodes.Required).WithMessage("Write how well.");
        RuleFor(w => w.Criterion!.Ar).MaximumLength(MaxLength).When(w => w.Criterion is not null);
        RuleFor(w => w.Criterion!.En).MaximumLength(MaxLength).When(w => w.Criterion is not null);
    }

    public static ObjectiveWords WordsOf(IepObjectiveWording wording) =>
        new(Written.OrNull(wording.Performance!), Written.OrNull(wording.Condition!), Written.OrNull(wording.Criterion!));

    private static bool IsWritten(IepText? text) => text is not null && Written.OrNull(text) is not { Ar: null, En: null };
}

internal sealed class WritePendingObjectiveValidator : AbstractValidator<WritePendingObjectiveCommand>
{
    public WritePendingObjectiveValidator()
    {
        RuleFor(c => c.Wording).NotNull();
        RuleFor(c => c.Wording!).SetValidator(new IepObjectiveWordingValidator()).When(c => c.Wording is not null);
        RuleFor(c => c.PointIds).NotNull();
        RuleFor(c => c.DomainId).NotNull().When(c => c.PointIds is { Count: 0 }).WithMessage("Name the points or the domain it is for.");
        RuleFor(c => c.DomainId).Null().When(c => c.PointIds is { Count: > 0 }).WithMessage("Its points say its domain.");
        RuleFor(c => c.SubjectId).Null().When(c => c.DomainId is null).WithMessage("Only a domain is given a subject.");
    }
}

internal sealed class WritePendingObjectiveHandler(
    IepEditWrites edits, NewObjectiveReads starts, IPickedEntryDirectory picked, IDefinitionDirectory definitions, TimeProvider clock)
    : ICommandHandler<WritePendingObjectiveCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(WritePendingObjectiveCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindToAddObjectiveAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        Result<IReadOnlyList<IepPoint>> points = PickedPoints.Of(iep, command.PointIds!, null);
        if (points.IsFailure)
        {
            return points.Error;
        }

        IReadOnlyList<IepPoint> covered = points.Value!;
        Result<(PickedEntry Domain, PickedEntry? Subject)?> place = await PlaceAsync(command, ct);
        if (place.IsFailure)
        {
            return place.Error;
        }

        PickedObjective objective = ObjectiveOf(
            IepObjectiveWordingValidator.WordsOf(command.Wording!), covered, await starts.ChecklistRuleAsync(iep, covered, ct), iep);
        Guid? responsible = await starts.ResponsibleAsync(found.Value.Rights, covered, ct);
        DateTimeOffset now = clock.GetUtcNow();
        (IepObjective written, IReadOnlyList<IepChange> changes) = place.Value is { } at
            ? iep.WriteObjective(objective, at.Domain, at.Subject, responsible, edits.UserId, now)
            : iep.WriteObjective(objective, covered, responsible, edits.UserId, now);
        edits.Tell(new PendingObjectiveSent(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, written.Id, edits.UserId));
        return await edits.SaveAsync(found.Value, IepHistoryKind.PendingObjectiveWritten, changes, now, ct);
    }

    /// <summary>Measured as the catalog would: a quantity for a point that is one, else a rating with the highest target.</summary>
    private static PickedObjective ObjectiveOf(ObjectiveWords words, IReadOnlyList<IepPoint> covered, MasteryRule? checklistRule, IndividualPlan iep)
    {
        bool isQuantity = covered.Count > 0 && covered[0].Type == PointType.Quantity;
        MasteryRule rule = checklistRule ?? new MasteryRule(iep.MasterySessions, iep.MasteryConsecutive);
        return new PickedObjective(
            null, words, isQuantity ? MeasurementType.Quantity : MeasurementType.Rating, isQuantity ? null : CatalogDefinitions.HighestRating, null, null,
            rule.Sessions, rule.Consecutive, checklistRule is null, null, null, []);
    }

    /// <summary>The domain and the subject of one without points; null for one with points.</summary>
    private async Task<Result<(PickedEntry Domain, PickedEntry? Subject)?>> PlaceAsync(WritePendingObjectiveCommand command, CancellationToken ct)
    {
        if (command.DomainId is not { } domainId)
        {
            return Result.Success<(PickedEntry, PickedEntry?)?>(null);
        }

        // First kept and then read: what is active now cannot be deleted before the IEP that has it is saved.
        await picked.KeepAsync([domainId], ct);
        if (await definitions.GetAsync(domainId, ct) is not { Type: CatalogDefinitions.Domain, IsActive: true } domain)
        {
            return IepErrors.GoalDomainNotOffered;
        }

        bool isAcademic = domain.Code == CatalogDefinitions.AcademicDomainCode;
        if (command.SubjectId is not { } subjectId)
        {
            return isAcademic ? IepErrors.GoalSubjectNeeded : Result.Success<(PickedEntry, PickedEntry?)?>((EntryOf(domain), null));
        }

        return isAcademic && await definitions.GetAsync(subjectId, ct) is { Type: CatalogDefinitions.EducationSubject, IsActive: true } subject
            ? Result.Success<(PickedEntry, PickedEntry?)?>((EntryOf(domain), EntryOf(subject)))
            : IepErrors.GoalSubjectNotOffered;
    }

    private static PickedEntry EntryOf(DefinitionSummary entry) => new(entry.Id, entry.Code, entry.NameAr, entry.NameEn);
}

internal sealed class RewordPendingObjectiveValidator : AbstractValidator<RewordPendingObjectiveCommand>
{
    public RewordPendingObjectiveValidator()
    {
        RuleFor(c => c.Wording).NotNull();
        RuleFor(c => c.Wording!).SetValidator(new IepObjectiveWordingValidator()).When(c => c.Wording is not null);
    }
}

internal sealed class RewordPendingObjectiveHandler(IepEditWrites edits) : ICommandHandler<RewordPendingObjectiveCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RewordPendingObjectiveCommand command, CancellationToken ct = default)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, supervisorOnly: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange iep, IepObjective objective) = found.Value!;
        return !objective.IsPending ? IepErrors.ObjectiveNotPending : await edits.SaveAsync(iep, IepHistoryKind.PendingObjectiveChanged, Reword, ct);

        IReadOnlyList<IepChange> Reword(IndividualPlan i, DateTimeOffset now)
        {
            if (objective.OwnText == OwnTextState.Rejected)
            {
                edits.Tell(new PendingObjectiveSent(Guid.CreateVersion7(), now, i.Id, i.StudentId, objective.Id, edits.UserId));
            }

            return i.Changed(objective.Reword(IepObjectiveWordingValidator.WordsOf(command.Wording!), now), now);
        }
    }
}

internal sealed class ApprovePendingObjectiveHandler(IepEditWrites edits) : ICommandHandler<ApprovePendingObjectiveCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ApprovePendingObjectiveCommand command, CancellationToken ct = default)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, supervisorOnly: true, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange iep, IepObjective objective) = found.Value!;
        return objective.OwnText != OwnTextState.Waiting ? IepErrors.ObjectiveNotWaiting
            : await edits.SaveAsync(iep, IepHistoryKind.PendingObjectiveApproved, Approve, ct);

        IReadOnlyList<IepChange> Approve(IndividualPlan i, DateTimeOffset now)
        {
            // The catalog links an objective to a skill item, so one of a domain stays on this IEP.
            if (i.PointsOf(objective) is [var first, ..])
            {
                edits.Tell(new PendingObjectiveApproved(
                    Guid.CreateVersion7(), now, objective.Id, i.Id, first.SkillItemId, objective.PerformanceAr, objective.PerformanceEn, objective.ConditionAr,
                    objective.ConditionEn, objective.CriterionAr, objective.CriterionEn));
            }

            return i.Changed(objective.Approve(edits.UserId, now), now);
        }
    }
}

internal sealed class RejectPendingObjectiveValidator : AbstractValidator<RejectPendingObjectiveCommand>
{
    public RejectPendingObjectiveValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class RejectPendingObjectiveHandler(IepEditWrites edits) : ICommandHandler<RejectPendingObjectiveCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RejectPendingObjectiveCommand command, CancellationToken ct = default)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, supervisorOnly: true, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange iep, IepObjective objective) = found.Value!;
        return objective.OwnText != OwnTextState.Waiting ? IepErrors.ObjectiveNotWaiting
            : await edits.SaveAsync(iep, IepHistoryKind.PendingObjectiveRejected, Reject, ct);

        IReadOnlyList<IepChange> Reject(IndividualPlan i, DateTimeOffset now)
        {
            edits.Tell(new PendingObjectiveRejected(Guid.CreateVersion7(), now, i.Id, i.StudentId, objective.Id, edits.UserId));
            return i.Changed(objective.Reject(command.Reason!.Trim(), edits.UserId, now), now);
        }
    }
}

internal sealed class RemoveIepObjectiveHandler(IepEditWrites edits) : ICommandHandler<RemoveIepObjectiveCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveIepObjectiveCommand command, CancellationToken ct = default)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, supervisorOnly: false, ct);
        return found.IsFailure ? found.Error
            : !found.Value!.Iep.MayRemove(found.Value.Objective) ? IepErrors.RemoveOnDraftOnly
            : await edits.SaveAsync(found.Value.In, IepHistoryKind.ObjectiveRemoved, (i, now) => i.RemoveObjective(found.Value.Objective, now), ct);
    }
}

internal sealed class ListMyPendingObjectivesHandler(IepDbContext db, IepAccess access, ICurrentUser user)
    : IQueryHandler<ListMyPendingObjectivesQuery, IReadOnlyList<MyPendingObjective>>
{
    public async Task<Result<IReadOnlyList<MyPendingObjective>>> HandleAsync(ListMyPendingObjectivesQuery query, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        var rejected = await db.Objectives.AsNoTracking().Where(o => o.AuthorId == me && o.OwnText == OwnTextState.Rejected)
            .Join(db.Ieps.Where(i => i.Status == IepStatus.Draft || i.Status == IepStatus.Active), o => o.IepId, i => i.Id, (o, i) => new
            {
                o.Id,
                o.IepId,
                o.PerformanceAr,
                o.PerformanceEn,
                o.RejectReason,
                o.RejectCode,
                Since = o.DecidedAt!.Value,
                i.StudentId,
            }).ToListAsync(ct);
        var students = (await access.WorksOnAsync([.. rejected.Select(r => r.StudentId).Distinct()], ct)).ToDictionary(s => s.Id);
        return Result.Success<IReadOnlyList<MyPendingObjective>>(
        [
            .. rejected.Where(r => students.ContainsKey(r.StudentId)).OrderBy(r => r.Since).ThenBy(r => r.Id).Select(r => new MyPendingObjective(
                r.Id, r.IepId, new IepText(r.PerformanceAr, r.PerformanceEn), IepReads.StudentOf(students[r.StudentId]), nameof(OwnTextState.Rejected),
                r.RejectReason, r.Since, r.RejectCode?.ToString())),
        ]);
    }
}
