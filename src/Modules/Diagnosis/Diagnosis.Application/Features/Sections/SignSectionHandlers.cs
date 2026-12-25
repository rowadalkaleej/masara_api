using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Diagnosis.Application.Features.EducationalDiagnoses;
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

/// <summary>Signs under the caller's own name. Items without an answer do not stop it. The last signature submits the
/// diagnosis.</summary>
internal sealed class SignSectionHandler(DiagnosisDbContext db, SectionReads sections, DiagnosisAccess access, TimeProvider clock)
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
        DateTimeOffset now = clock.GetUtcNow();
        section.Sign(access.UserId, now);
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

/// <summary>Opens a signed section again. The one who signed it is told with the reason, unless they may no longer fill it:
/// the reason is about the student.</summary>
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
        if (signedBy != access.UserId && await StillFillsAsync(signedBy, section, diagnosis.StudentId, ct))
        {
            db.Outbox().Enqueue(new SectionReturned(Guid.CreateVersion7(), now, section.Id, diagnosis.StudentId, signedBy));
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
