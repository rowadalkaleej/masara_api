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
    IepDbContext db, CareTeamReads careTeams, IepReads ieps, IepEndReads ends, NextStepReads next, CalendarReads calendar,
    BranchDateReads dates)
{
    /// <summary>What the activation does to the Active IEP of the student. It ends as one that ends by itself: nobody decides any more on what
    /// waits.</summary>
    public async Task<IepToEnd> ToEndAsync(Guid activeIepId, StudentSummary student, CancellationToken ct)
    {
        IndividualPlan active = await db.Ieps.AsNoTracking().Include(i => i.Objectives).WithParts().SingleAsync(i => i.Id == activeIepId, ct);
        return new IepToEnd(
            active.Id, active.StartDate!.Value, active.EndDate!.Value, await ends.WaitingAsync(active, ct), await ends.UnfinishedAsync(active, student, ct));
    }

    /// <param name="iep">With its objectives and its parts.</param>
    public async Task<DraftStanding> StandingAsync(IndividualPlan iep, StudentSummary student, DateTimeOffset now, CancellationToken ct)
    {
        DateOnly today = BranchDateReads.DateIn(await dates.ZoneAsync(student.BranchId, ct), now);
        List<SessionService> services = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToListAsync(ct);
        IReadOnlyList<string> missing = iep.MissingToActivate(
            services, await careTeams.WithAccessAsync(student, ct), hasStudentLeft: !student.IsApplicantOrEnrolled, today);
        Guid? active = await db.Ieps.Where(i => i.StudentId == iep.StudentId && i.Status == IepStatus.Active && i.Id != iep.Id)
            .Select(i => (Guid?)i.Id).SingleOrDefaultAsync(ct);

        CurrentCalendar current = await calendar.CurrentAsync(ct);
        return new DraftStanding(
            today, iep.EndFrom(today, current.YearEnd), [.. current.Terms.Where(t => t.EndDate >= today)], missing, active,
            [.. services.Where(s => !s.HasEnded(today)).Select(s => s.Id)]);
    }

    /// <summary>That the student is no longer Eligible, and the optional parts that the IEP does without. What is only suggested is not on
    /// it.</summary>
    public async Task<IReadOnlyList<IepActivationWarning>> WarningsAsync(IndividualPlan iep, StudentSummary student, DateOnly today, CancellationToken ct)
    {
        List<IepActivationWarning> warnings = [];
        if (await next.NoLongerEligibleAsync(student, ct) is { } last)
        {
            warnings.Add(new IepActivationWarning("NoLongerEligible", Diagnosis: new IepLastDiagnosis(last.Id, last.Outcome)));
        }

        if (!await db.Accommodations.AnyAsync(a => a.IepId == iep.Id && a.AddedAt != null, ct))
        {
            warnings.Add(new IepActivationWarning("NoAccommodation"));
        }

        if (!await db.SupportServices.AnyAsync(s => s.IepId == iep.Id && s.AddedAt != null && (s.EndDate == null || s.EndDate > today), ct))
        {
            warnings.Add(new IepActivationWarning("NoSupportService"));
        }

        if (iep.IsUnfilled(IepSection.Consultation))
        {
            warnings.Add(new IepActivationWarning("NoConsultation"));
        }

        IReadOnlyList<EntryName> uncovered = await ieps.UncoveredSpecializationsAsync(student, ct);
        return [.. warnings, .. uncovered.Select(s => new IepActivationWarning("UncoveredSpecialization", new IepEntry(s.Id, s.Code, s.NameAr, s.NameEn)))];
    }
}

/// <summary>The parts of an IEP that a guardian can be shown, as a request names them.</summary>
internal static class GuardianParts
{
    /// <summary>On every IEP, whatever a Supervisor chooses. They are no parts of the catalog, and are refused by name.</summary>
    private static readonly string[] NeverShown = ["Consultation", "Reviews", "InternalNotes", "GroupSessionMedia"];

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
        if (IepAccess.RefusalOf(rights, rights.Right == IepRight.Change) is { } refusal)
        {
            return refusal;
        }

        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Objectives).WithParts().SingleAsync(i => i.Id == query.Id, ct);
        if (iep.Status != IepStatus.Draft)
        {
            return IepErrors.ActivateOnDraftOnly;
        }

        DraftStanding standing = await activation.StandingAsync(iep, rights.Student!, clock.GetUtcNow(), ct);
        return new IepActivation(
            standing.Today, standing.ProposedEnd, [.. standing.TermsLeft.Select(t => new IepTermEnd(t.Id, t.NameAr, t.NameEn, t.EndDate))], standing.Missing,
            await activation.WarningsAsync(iep, rights.Student!, standing.Today, ct), standing.ActiveIepId, iep.GuardianSees,
            standing.ActiveIepId is { } active ? await activation.ToEndAsync(active, rights.Student!, ct) : null);
    }
}

internal sealed class ActivateIepValidator : AbstractValidator<ActivateIepCommand>
{
    public ActivateIepValidator() => RuleFor(c => c.GuardianSees).AreGuardianParts();
}

/// <summary>One step, without a chain of approvals. The student's lock is taken before anything is read that this decides on, so of two at
/// once the second finds what the first did. The Active IEP that the command names is Completed at the same moment.</summary>
internal sealed class ActivateIepHandler(
    IepDbContext db, IepEditWrites edits, ActivationReads activation, IepEndWrites ends, SessionWrites sessions, SessionFormReads forms, TimeProvider clock)
    : ICommandHandler<ActivateIepCommand, IepItem>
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
        if (standing.Missing.Contains(IndividualPlan.StudentLeft))
        {
            return IepErrors.ActivationStudentLeft;
        }

        if (standing.ActiveIepId is { } another && another != command.EndsIepId)
        {
            return IepErrors.AnotherIsActive(another);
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

        // Saved before the next one becomes Active: the database never holds two.
        if (standing.ActiveIepId is { } current)
        {
            await ends.EndAsync(
                await db.Ieps.Include(i => i.Objectives).SingleAsync(i => i.Id == current, ct), found.Value.Rights.Student!, IepEndKind.NextActivated, null,
                edits.UserId, now, ct);
        }

        IReadOnlyList<IepChange> changes = iep.Activate(standing.Today, end, guardianView.Value!, edits.UserId, now);
        await forms.HoldLatestAsync(iep, ct);
        Result<IReadOnlyList<IepChange>> followed = await sessions.FollowAllAsync(found.Value, ct);
        if (followed.IsFailure)
        {
            return followed.Error;
        }

        edits.Tell(new IepActivated(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, standing.Today, end, standing.RunningServices, edits.UserId));
        if (iep.IsVisibleToGuardians)
        {
            edits.Tell(new IepShownToGuardian(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, edits.UserId));
        }

        return await edits.SaveAsync(found.Value, IepHistoryKind.Activated, [.. changes, .. followed.Value!], now, ct);
    }
}
