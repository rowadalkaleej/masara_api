using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Education.Contracts;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>How a Draft IEP stands on the day somebody wants to activate it.</summary>
/// <param name="ProposedEnd">Null when its length gives none.</param>
/// <param name="ActiveIepId">Another IEP of the student that is Active.</param>
/// <param name="RunningServices">Its session services that have not ended.</param>
internal sealed record DraftStanding(
    DateOnly Today, DateOnly? ProposedEnd, IReadOnlyList<TermSummary> TermsLeft, IReadOnlyList<string> Missing, Guid? ActiveIepId,
    IReadOnlyList<Guid> RunningServices);

/// <summary>What an activation is decided on. The page before it and the activation itself read the same.</summary>
internal sealed class ActivationReads(
    IepDbContext db, CareTeamReads careTeams, IepReads ieps, IEducationDirectory education, BranchDateReads dates)
{
    /// <param name="iep">With its objectives and its parts.</param>
    public async Task<DraftStanding> StandingAsync(IndividualPlan iep, StudentSummary student, DateTimeOffset now, CancellationToken ct)
    {
        DateOnly today = BranchDateReads.DateIn(await dates.ZoneAsync(student.BranchId, ct), now);
        List<SessionService> services = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToListAsync(ct);
        IReadOnlyList<string> missing = iep.MissingToActivate(services, await careTeams.WithAccessAsync(student, ct), today);
        Guid? active = await db.Ieps.Where(i => i.StudentId == iep.StudentId && i.Status == IepStatus.Active && i.Id != iep.Id)
            .Select(i => (Guid?)i.Id).SingleOrDefaultAsync(ct);

        // One calendar for every branch, so its current year is that of the branch.
        Guid? year = await education.GetCurrentYearAsync(ct);
        DateOnly? yearEnd = year is { } id ? (await education.GetYearsAsync([id], ct)).Single().EndDate : null;
        IReadOnlyList<TermSummary> terms = year is { } of ? await education.GetTermsAsync(of, ct) : [];
        return new DraftStanding(
            today, iep.EndFrom(today, yearEnd), [.. terms.Where(t => t.EndDate >= today)], missing, active,
            [.. services.Where(s => !s.HasEnded(today)).Select(s => s.Id)]);
    }

    /// <summary>The optional parts that it does without. What is only suggested is not on the IEP.</summary>
    public async Task<IReadOnlyList<IepActivationWarning>> WarningsAsync(IndividualPlan iep, StudentSummary student, DateOnly today, CancellationToken ct)
    {
        List<IepActivationWarning> warnings = [];
        if (!await db.Accommodations.AnyAsync(a => a.IepId == iep.Id && a.AddedAt != null, ct))
        {
            warnings.Add(new IepActivationWarning("NoAccommodation", null));
        }

        if (!await db.SupportServices.AnyAsync(s => s.IepId == iep.Id && s.AddedAt != null && (s.EndDate == null || s.EndDate > today), ct))
        {
            warnings.Add(new IepActivationWarning("NoSupportService", null));
        }

        if (iep.IsUnfilled(IepSection.Consultation))
        {
            warnings.Add(new IepActivationWarning("NoConsultation", null));
        }

        IReadOnlyList<EntryName> uncovered = await ieps.UncoveredSpecializationsAsync(student, ct);
        return [.. warnings, .. uncovered.Select(s => new IepActivationWarning("UncoveredSpecialization", new IepEntry(s.Id, s.Code, s.NameAr, s.NameEn)))];
    }
}

/// <summary>The parts of an IEP that a guardian can be shown, as a request names them.</summary>
internal static class GuardianParts
{
    /// <summary>On every IEP, whatever a Supervisor chooses. They are no parts of the catalog, and are refused by name.</summary>
    private static readonly string[] NeverShown = ["Consultation", "InternalNotes", "GroupSessionMedia"];

    public static void AreGuardianParts<T>(this IRuleBuilder<T, IReadOnlyList<string>?> rule) =>
        rule.NotNull().Must(parts => parts is null || parts.All(p => CatalogDefinitions.GuardianParts.Contains(p) || NeverShown.Contains(p)))
            .WithErrorCode(ValidationErrorCodes.Invalid);

    /// <summary>Each once, in the order of the catalog.</summary>
    public static Result<IReadOnlyList<string>> Of(IReadOnlyList<string> requested) =>
        NeverShown.Where(requested.Contains).ToArray() is { Length: > 0 } never
            ? IepErrors.NeverShownToGuardian(never)
            : Result.Success<IReadOnlyList<string>>([.. CatalogDefinitions.GuardianParts.Where(requested.Contains)]);
}

internal sealed class GetIepActivationHandler(IepDbContext db, IepAccess access, ActivationReads activation, TimeProvider clock)
    : IQueryHandler<GetIepActivationQuery, IepActivation>
{
    public async Task<Result<IepActivation>> HandleAsync(GetIepActivationQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (rights.Right != IepRight.Change)
        {
            return rights.Right == IepRight.None ? IepErrors.IepNotFound : IepErrors.IepSupervisorOnly;
        }

        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Objectives).WithParts().SingleAsync(i => i.Id == query.Id, ct);
        if (iep.Status != IepStatus.Draft)
        {
            return IepErrors.ActivateOnDraftOnly;
        }

        DraftStanding standing = await activation.StandingAsync(iep, rights.Student!, clock.GetUtcNow(), ct);
        return new IepActivation(
            standing.Today, standing.ProposedEnd, [.. standing.TermsLeft.Select(t => new IepTermEnd(t.Id, t.NameAr, t.NameEn, t.EndDate))], standing.Missing,
            await activation.WarningsAsync(iep, rights.Student!, standing.Today, ct), standing.ActiveIepId, iep.GuardianSees);
    }
}

internal sealed class ActivateIepValidator : AbstractValidator<ActivateIepCommand>
{
    public ActivateIepValidator() => RuleFor(c => c.GuardianSees).AreGuardianParts();
}

/// <summary>One step, without a chain of approvals. The student's lock is taken before anything is read that this decides on, so of two at
/// once the second finds what the first did.</summary>
internal sealed class ActivateIepHandler(IepEditWrites edits, ActivationReads activation, TimeProvider clock) : ICommandHandler<ActivateIepCommand, IepItem>
{
    private static readonly ValidationError EndDateNeeded =
        new([new FieldError("endDate", ValidationErrorCodes.Required, "The length of the IEP gives no end date now, so name one.")]);

    public async Task<Result<IepItem>> HandleAsync(ActivateIepCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct, IepErrors.ActivateOnDraftOnly);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Result<IReadOnlyList<string>> guardianView = GuardianParts.Of(command.GuardianSees!);
        if (guardianView.IsFailure)
        {
            return guardianView.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        DateTimeOffset now = clock.GetUtcNow();
        DraftStanding standing = await activation.StandingAsync(iep, found.Value.Rights.Student!, now, ct);
        if (standing.ActiveIepId is { } active)
        {
            return IepErrors.AnotherIsActive(active);
        }

        if (standing.Missing.Count > 0)
        {
            return IepErrors.ActivationIncomplete(standing.Missing);
        }

        if ((command.EndDate ?? standing.ProposedEnd) is not { } end)
        {
            return EndDateNeeded;
        }

        if (end < standing.Today)
        {
            return ServiceDates.EndsBeforeItStarts;
        }

        IReadOnlyList<IepChange> changes = iep.Activate(standing.Today, end, guardianView.Value!, edits.UserId, now);
        edits.Tell(new IepActivated(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, standing.Today, end, standing.RunningServices, edits.UserId));
        if (iep.IsVisibleToGuardians)
        {
            edits.Tell(new IepShownToGuardian(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, edits.UserId));
        }

        return await edits.SaveAsync(found.Value, IepHistoryKind.Activated, changes, now, ct);
    }
}

internal sealed class ChangeGuardianViewValidator : AbstractValidator<ChangeGuardianViewCommand>
{
    public ChangeGuardianViewValidator() => RuleFor(c => c.GuardianSees).AreGuardianParts();
}

internal sealed class ChangeGuardianViewHandler(IepEditWrites edits, TimeProvider clock) : ICommandHandler<ChangeGuardianViewCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeGuardianViewCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        if (iep.Status != IepStatus.Active)
        {
            return IepErrors.GuardianViewOnActiveOnly;
        }

        Result<IReadOnlyList<string>> next = GuardianParts.Of(command.GuardianSees!);
        if (next.IsFailure)
        {
            return next.Error;
        }

        bool wasVisible = iep.IsVisibleToGuardians;
        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyList<IepChange> changes = iep.ChangeGuardianView(next.Value!, edits.UserId, now);
        if (changes.Count == 0)
        {
            return await edits.ItemAsync(found.Value, ct);
        }

        if (!wasVisible)
        {
            edits.Tell(new IepShownToGuardian(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, edits.UserId));
        }

        return await edits.SaveAsync(found.Value, IepHistoryKind.GuardianViewChanged, changes, now, ct);
    }
}
