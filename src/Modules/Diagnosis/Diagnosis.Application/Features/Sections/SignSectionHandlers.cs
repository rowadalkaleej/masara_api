using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using Diagnosis.Application.Features.EducationalDiagnoses;
using Diagnosis.Application.Features.MedicalDiagnoses;
using Diagnosis.Contracts;
using Diagnosis.Contracts.EducationalDiagnoses;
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
    public static readonly string PriorityMessage = $"A priority is a whole number from {ItemProposal.LowestPriority} to {ItemProposal.HighestPriority}.";

    public SignSectionValidator()
    {
        RuleFor(c => c.Proposals).NotNull();
        RuleFor(c => c.Proposals).Must(OncePerItem).WithErrorCode(ValidationErrorCodes.Invalid).WithMessage("Propose one decision for each item.");
        RuleForEach(c => c.Proposals).NotNull().SetValidator(new ProposalValidator());
    }

    private static bool OncePerItem(IReadOnlyList<ProposalInput>? proposals)
    {
        Guid[] items = [.. (proposals ?? []).Select(p => p?.ItemId).OfType<Guid>()];
        return items.Distinct().Count() == items.Length;
    }

    /// <summary>One that fits, or none.</summary>
    public static bool IsPriority(decimal? sent) =>
        sent is not { } priority
            || priority is >= ItemProposal.LowestPriority and <= ItemProposal.HighestPriority && decimal.Truncate(priority) == priority;

    private sealed class ProposalValidator : AbstractValidator<ProposalInput>
    {
        public ProposalValidator()
        {
            RuleFor(p => p.ItemId).NotEmpty();
            RuleFor(p => p.Decision).NotNull().Must(EnumNames.Has<ProposedDecision>).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(p => p.Priority).Must(IsPriority).WithErrorCode(ValidationErrorCodes.Range)
                .WithMessage(PriorityMessage);
            RuleFor(p => p.Note).MaximumLength(DiagnosisSection.NoteMaxLength);
            RuleFor(p => p.IsNoteInternal).NotNull();
        }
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
        ProposedItem[] proposed =
        [
            .. command.Proposals!.Select(p => new ProposedItem(
                p.ItemId!.Value, Enum.Parse<ProposedDecision>(p.Decision!), (int?)p.Priority, p.Note, p.IsNoteInternal!.Value)),
        ];
        Result decided = section.CheckProposals(proposed, diagnosis.WeakPointLine, await ages.InMonthsAsync(diagnosis, ct));
        if (decided.IsFailure)
        {
            return decided.Error;
        }

        // Saved first, because an item has one current proposal at a time.
        DateTimeOffset now = clock.GetUtcNow();
        section.ReplaceProposals(now);
        await db.SaveChangesAsync(ct);
        section.Sign(proposed, access.UserId, now);
        bool othersAreSigned = !await db.Sections.AnyAsync(
            s => s.EducationalDiagnosisId == diagnosis.Id && s.Id != section.Id && s.State != SectionState.Signed, ct);
        if (diagnosis.FollowSections(othersAreSigned, now))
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
        section.Return(command.Reason, access.UserId, now);
        diagnosis.FollowSections(allSigned: false, now);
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

internal sealed class CancelEducationalDiagnosisValidator : AbstractValidator<CancelEducationalDiagnosisCommand>
{
    public CancelEducationalDiagnosisValidator() => RuleFor(c => c.Reason).MaximumLength(EducationalDiagnosis.CancelReasonMaxLength);
}

internal sealed class CancelEducationalDiagnosisHandler(
    DiagnosisDbContext db, EducationalDiagnosisReads diagnoses, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<CancelEducationalDiagnosisCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(CancelEducationalDiagnosisCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await diagnoses.FindToChangeAsync(command.Id, command.ExpectedVersion, DiagnosisErrors.DiagnosisSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        found.Value!.Cancel(command.Reason, access.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await diagnoses.ItemAsync(found.Value, ct);
    }
}
