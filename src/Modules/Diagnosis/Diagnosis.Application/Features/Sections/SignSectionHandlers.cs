using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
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
        RuleFor(c => c.Proposals).Must(OncePerItem).WithErrorCode(ValidationErrorCodes.Invalid).WithMessage("Propose one decision for each item.");
        RuleForEach(c => c.Proposals).NotNull().SetValidator(new DecisionInputValidator());
    }

    private static bool OncePerItem(IReadOnlyList<DecisionInput>? proposals)
    {
        Guid[] items = [.. (proposals ?? []).Select(p => p?.ItemId).OfType<Guid>()];
        return items.Distinct().Count() == items.Length;
    }
}

/// <summary>Signs under the caller's own name, with the decisions they propose. Items without an answer do not stop it, a weak
/// point without a decision does. The last signature submits the diagnosis.</summary>
internal sealed class SignSectionHandler(
    DiagnosisDbContext db, SectionReads sections, StudentAgeReads ages, DiagnosisAccess access, TimeProvider clock)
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
        Result decided = section.CheckProposals(proposed, diagnosis.WeakPointLine, await ages.InMonthsAsync(diagnosis, ct));
        Result replaced = decided.IsSuccess ? section.ReplaceProposals(now) : decided;
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        // Saved first, because an item has one current proposal at a time.
        await db.SaveChangesAsync(ct);
        Result signed = section.Sign(proposed, access.UserId, now);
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
            if (await StillFillsAsync(told, section, diagnosis.StudentId, ct))
            {
                db.Outbox().Enqueue(new SectionReturned(Guid.CreateVersion7(), now, section.Id, diagnosis.StudentId, told));
            }
        }

        await db.SaveChangesAsync(ct);
        return await sections.DetailsAsync(found.Value, ct);
    }

    private async Task<bool> StillFillsAsync(Guid userId, DiagnosisSection section, Guid studentId, CancellationToken ct) =>
        section.AssigneeId == userId && (await access.OnCareTeamsAsync([(studentId, userId)], ct)).Count > 0
            || await supervision.CanActAsSupervisorAsync(userId, studentId, ct);
}
