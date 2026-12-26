using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

/// <summary>The mark on the student's profile. Every opening of the student file asks for it, so beside the access check there is
/// one query.</summary>
internal sealed class GetReportMarkHandler(DiagnosisDbContext db, DiagnosisAccess access) : IQueryHandler<GetReportMarkQuery, ReportMark>
{
    public async Task<Result<ReportMark>> HandleAsync(GetReportMarkQuery query, CancellationToken ct = default)
    {
        if (await access.ToStudentAsync(query.StudentId, ct) == StudentAccess.None)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        // For each record that counts, whether nothing is owed any more.
        List<bool> settled = await db.MedicalDiagnoses.Where(d => d.StudentId == query.StudentId && d.State == MedicalDiagnosisState.Current)
            .Select(d => d.ReportNotRequired || db.MedicalFiles.Any(f => f.MedicalDiagnosisId == d.Id && f.Kind == MedicalFileKind.Report))
            .ToListAsync(ct);
        return new ReportMark(settled.Count == 0 || settled.Contains(false));
    }
}

internal sealed class SetReportExpectationValidator : AbstractValidator<SetReportExpectationCommand>
{
    public SetReportExpectationValidator()
    {
        RuleFor(c => c.NotRequired).NotNull();
        RuleFor(c => c.ExpectedOn).Null().When(c => c.NotRequired == true)
            .WithErrorCode(ValidationErrorCodes.Invalid).WithMessage("A report that is not required has no expected date.");
    }
}

internal sealed class SetReportExpectationHandler(
    DiagnosisDbContext db, DiagnosisAccess access, MedicalDiagnosisReads reads, TodayReads today, TimeProvider clock)
    : ICommandHandler<SetReportExpectationCommand, MedicalDiagnosisItem>
{
    public async Task<Result<MedicalDiagnosisItem>> HandleAsync(SetReportExpectationCommand command, CancellationToken ct = default)
    {
        if (await db.MedicalDiagnoses.SingleOrDefaultAsync(d => d.Id == command.MedicalDiagnosisId, ct) is not { } record)
        {
            return DiagnosisErrors.MedicalDiagnosisNotFound;
        }

        if (await access.RefusalAsync(record.StudentId, DiagnosisErrors.MedicalDiagnosisNotFound, DiagnosisErrors.MedicalDiagnosisSupervisorOnly, ct)
            is { } refusal)
        {
            return refusal;
        }

        // Not in the validator, which does not know the student and so not the school's date.
        if (command.ExpectedOn is { } expectedOn && expectedOn < await today.ForStudentAsync(record.StudentId, ct))
        {
            return new ValidationError([new FieldError("expectedOn", ValidationErrorCodes.Range, "The expected date is today or later.")]);
        }

        if (record.State != MedicalDiagnosisState.Current)
        {
            return DiagnosisErrors.AlreadyNoLongerApplies;
        }

        // Before the version: attaching a file does not change it, so the client may not know that the report has come.
        if (await db.MedicalFiles.AnyAsync(f => f.MedicalDiagnosisId == record.Id && f.Kind == MedicalFileKind.Report, ct))
        {
            return DiagnosisErrors.ReportOnFile;
        }

        if (command.ExpectedVersion is { } expected && expected != record.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        record.ExpectReport(command.ExpectedOn, command.NotRequired!.Value);
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), clock.GetUtcNow(), record.StudentId));
        await db.SaveChangesAsync(ct);
        return await reads.ItemForSupervisorAsync(record, ct);
    }
}
