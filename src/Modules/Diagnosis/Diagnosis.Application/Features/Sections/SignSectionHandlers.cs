using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using Catalog.Contracts.Rating;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Sections;

internal sealed class SignSectionValidator : AbstractValidator<SignSectionCommand>
{
    public SignSectionValidator()
    {
        RuleFor(c => c.Proposals).NotNull();
        RuleFor(c => c.Proposals).Must(p => ItemRules.OncePerItem(p?.Select(x => x?.ItemId))).WithErrorCode(ValidationErrorCodes.Invalid).WithMessage("Propose one decision for each item.");
        RuleForEach(c => c.Proposals).NotNull().SetValidator(new DecisionInputValidator());
    }
}

/// <summary>Signs under the caller's own name, with the decisions they propose. Items without an answer do not stop it, a weak
/// point without a decision does. The last signature submits the diagnosis. Whoever returned the section is told, while they read
/// it.</summary>
internal sealed class SignSectionHandler(
    DiagnosisDbContext db, SectionReads sections, StudentAgeReads ages, DiagnosisAccess access, IRatingScaleDirectory ratingScale, TimeProvider clock)
    : ICommandHandler<SignSectionCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(SignSectionCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindToChangeAsync(command.Id, SectionRight.Fill, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (DiagnosisSection section, EducationalDiagnosis diagnosis) = (found.Value!.Section, found.Value.Diagnosis);
        DecidedItem[] proposed = command.Proposals!.ToDecided();
        DateTimeOffset now = clock.GetUtcNow();
        Result decided = section.CheckProposals(proposed, diagnosis.WeakPointLine, await ages.InMonthsAsync(diagnosis, found.Value.Rights.Student, ct));
        Result replaced = decided.IsSuccess ? section.ReplaceProposals(now) : decided;
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        // Saved first, because an item has one current proposal at a time.
        await db.SaveChangesAsync(ct);
        Guid? returnedBy = section.State == SectionState.Returned ? section.ReturnedBy : null;
        Result signed = section.Sign(proposed, await ratingScale.NowAsync(ct), access.UserId, now);
        if (signed.IsFailure)
        {
            return signed.Error;
        }

        bool othersAreSigned = !await db.Sections.AnyAsync(
            s => s.EducationalDiagnosisId == diagnosis.Id && s.Id != section.Id && s.State != SectionState.Signed, ct);
        Result<bool> submitted = diagnosis.FollowSections(othersAreSigned, now);
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        if (submitted.Value)
        {
            db.Outbox().Enqueue(new EducationalDiagnosisSubmitted(Guid.CreateVersion7(), now, diagnosis.Id, diagnosis.StudentId, access.UserId));
        }

        if (returnedBy is { } toTell && toTell != access.UserId && await access.ReadsAsync(toTell, found.Value.Rights.Student, ct))
        {
            db.Outbox().Enqueue(new SectionSignedAgain(
                Guid.CreateVersion7(), now, section.Id, diagnosis.StudentId, toTell, submitted.Value ? diagnosis.Id : null));
        }

        // A Supervisor may have signed a section that waited for a new assignee.
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, diagnosis.StudentId));
        await db.SaveChangesAsync(ct);
        return await sections.DetailsAsync(found.Value, ct);
    }
}

internal sealed class ReturnSectionValidator : AbstractValidator<ReturnSectionCommand>
{
    public ReturnSectionValidator() => RuleFor(c => c.Reason).MaximumLength(DiagnosisSection.ReasonMaxLength);
}

/// <summary>Opens a signed section again. The one who signed it and its assignee are told with the reason, unless they may no
/// longer fill it: the reason is about the student.</summary>
internal sealed class ReturnSectionHandler(
    DiagnosisDbContext db, SectionReads sections, DiagnosisAccess access, ISpecialEducationSupervision supervision, TimeProvider clock)
    : ICommandHandler<ReturnSectionCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(ReturnSectionCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindSignedToChangeAsync(command.Id, SectionRight.Supervise, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            return DiagnosisErrors.ReturnReasonRequired;
        }

        (DiagnosisSection section, EducationalDiagnosis diagnosis) = (found.Value!.Section, found.Value.Diagnosis);
        DateTimeOffset now = clock.GetUtcNow();
        Guid signedBy = section.SignedBy!.Value;
        Result returned = section.Return(command.Reason, access.UserId, now);
        Result reopened = returned.IsSuccess ? diagnosis.FollowSections(allSigned: false, now) : returned;
        if (reopened.IsFailure)
        {
            return reopened.Error;
        }

        foreach (Guid told in new[] { signedBy, section.AssigneeId ?? signedBy }.Distinct().Where(u => u != access.UserId))
        {
            if (await StillFillsAsync(told, section, found.Value.Rights.Student, ct))
            {
                db.Outbox().Enqueue(new SectionReturned(Guid.CreateVersion7(), now, section.Id, diagnosis.StudentId, told));
            }
        }

        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, diagnosis.StudentId));
        await db.SaveChangesAsync(ct);
        return await sections.DetailsAsync(found.Value, ct);
    }

    private async Task<bool> StillFillsAsync(Guid userId, DiagnosisSection section, StudentSummary student, CancellationToken ct) =>
        section.AssigneeId == userId && (await access.OnCareTeamsAsync([(student.Id, userId)], [student], ct)).Count > 0
            || await supervision.CanActAsSupervisorAsync(userId, student.Id, ct);
}
