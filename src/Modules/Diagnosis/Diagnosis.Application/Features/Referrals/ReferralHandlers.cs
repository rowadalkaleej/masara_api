using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using Diagnosis.Application.Features.EducationalDiagnoses;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Referrals;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Referrals;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Referrals;

internal sealed class SendReferralHandler(DiagnosisDbContext db, DiagnosisAccess access, ReferralReads reads, TimeProvider clock)
    : ICommandHandler<SendReferralCommand, ReferralItem>
{
    public async Task<Result<ReferralItem>> HandleAsync(SendReferralCommand command, CancellationToken ct = default)
    {
        if (await access.StudentToReferAsync(command.StudentId, ct) is not { } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (!student.IsApplicantOrEnrolled)
        {
            return DiagnosisErrors.StudentLeft;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var referral = Referral.Send(student.Id, command.Report!, access.UserId, now);
        db.Referrals.Add(referral);
        db.Outbox().Enqueue(new ReferralSubmitted(Guid.CreateVersion7(), now, referral.Id, student.Id, access.UserId));
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(referral, ct);
    }
}

/// <summary>The referral, tracked, for the user who decides it: 404 for those who may not see it, 403 for its sender and
/// for a reader of the student, who see it and are not a Supervisor of the student.</summary>
internal sealed class ReferralDecisionAccess(DiagnosisDbContext db, DiagnosisAccess access)
{
    public async Task<Result<Referral>> FindAsync(Guid id, CancellationToken ct)
    {
        if (await db.Referrals.SingleOrDefaultAsync(r => r.Id == id, ct) is not { } referral)
        {
            return DiagnosisErrors.ReferralNotFound;
        }

        StudentAccess may = await access.ToStudentAsync(referral.StudentId, ct);
        if (may == StudentAccess.Change)
        {
            return referral;
        }

        return may == StudentAccess.Read || referral.SentBy == access.UserId ? DiagnosisErrors.ReferralSupervisorOnly : DiagnosisErrors.ReferralNotFound;
    }
}

/// <summary>Accepts the referral and starts an educational diagnosis with it: a re-diagnosis when the student has an approved one,
/// otherwise a first diagnosis.</summary>
internal sealed class AcceptReferralHandler(
    DiagnosisDbContext db, ReferralDecisionAccess decisions, DiagnosisAccess access, IStudentDirectory students, ReferralReads reads,
    ReDiagnosisWrites reDiagnoses, TimeProvider clock) : ICommandHandler<AcceptReferralCommand, ReferralItem>
{
    public async Task<Result<ReferralItem>> HandleAsync(AcceptReferralCommand command, CancellationToken ct = default)
    {
        Result<Referral> found = await decisions.FindAsync(command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Referral referral = found.Value!;
        DateTimeOffset now = clock.GetUtcNow();
        Result accepted = referral.Accept(access.UserId, now);
        if (accepted.IsFailure)
        {
            return accepted.Error;
        }

        // The student may have left since the referral was sent; it stays Submitted and can still be declined.
        if ((await students.GetAsync([referral.StudentId], ct)).SingleOrDefault() is not { IsApplicantOrEnrolled: true })
        {
            return DiagnosisErrors.StudentLeft;
        }

        if (await db.OpenEducationalDiagnoses.AnyAsync(d => d.StudentId == referral.StudentId, ct))
        {
            return DiagnosisErrors.DiagnosisAlreadyOpen;
        }

        IReadOnlyList<Guid> useNewVersionOf = command.UseNewVersionOf ?? [];
        if (await db.LatestApprovedDiagnoses.AsNoTracking().SingleOrDefaultAsync(d => d.StudentId == referral.StudentId, ct) is { } last)
        {
            Result<EducationalDiagnosis> started = await reDiagnoses.StartAsync(last, referral.Id, useNewVersionOf, ct);
            if (started.IsFailure)
            {
                return started.Error;
            }
        }
        else if (useNewVersionOf.Count > 0)
        {
            return DiagnosisErrors.ChecklistNotUsed;
        }
        else
        {
            db.EducationalDiagnoses.Add(EducationalDiagnosis.StartFirst(referral.StudentId, referral.Id, access.UserId, now));
        }

        db.Outbox().Enqueue(new ReferralAccepted(Guid.CreateVersion7(), now, referral.Id, referral.StudentId, referral.SentBy));
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, referral.StudentId));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another diagnosis of the student was started at the same moment.
            return DiagnosisErrors.DiagnosisAlreadyOpen;
        }

        return await reads.ItemAsync(referral, ct);
    }
}

internal sealed class DeclineReferralHandler(
    DiagnosisDbContext db, ReferralDecisionAccess decisions, DiagnosisAccess access, ReferralReads reads, TimeProvider clock)
    : ICommandHandler<DeclineReferralCommand, ReferralItem>
{
    public async Task<Result<ReferralItem>> HandleAsync(DeclineReferralCommand command, CancellationToken ct = default)
    {
        Result<Referral> found = await decisions.FindAsync(command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Referral referral = found.Value!;
        DateTimeOffset now = clock.GetUtcNow();
        Result declined = referral.Decline(command.Reason!, access.UserId, now);
        if (declined.IsFailure)
        {
            return declined.Error;
        }

        db.Outbox().Enqueue(new ReferralDeclined(Guid.CreateVersion7(), now, referral.Id, referral.StudentId, referral.SentBy));
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, referral.StudentId));
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(referral, ct);
    }
}

/// <summary>One referral, for its sender and for everyone who reads the student's diagnosis.</summary>
internal sealed class GetReferralHandler(DiagnosisDbContext db, DiagnosisAccess access, ReferralReads reads) : IQueryHandler<GetReferralQuery, ReferralItem>
{
    public async Task<Result<ReferralItem>> HandleAsync(GetReferralQuery query, CancellationToken ct = default) =>
        await db.Referrals.AsNoTracking().SingleOrDefaultAsync(r => r.Id == query.Id, ct) is { } referral
            && (referral.SentBy == access.UserId || await access.ToStudentAsync(referral.StudentId, ct) != StudentAccess.None)
            ? await reads.ItemAsync(referral, ct)
            : DiagnosisErrors.ReferralNotFound;
}

internal sealed class ListReferralsHandler(DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory students, ReferralReads reads)
    : IQueryHandler<ListReferralsQuery, PageResponse<ReferralItem>>
{
    public async Task<Result<PageResponse<ReferralItem>>> HandleAsync(ListReferralsQuery query, CancellationToken ct = default)
    {
        IQueryable<Referral> rows = ReferralReads.Filter(db.Referrals.AsNoTracking(), query.State, query.StudentId);

        // The student's branch is the Students module's, so it is asked now instead of kept on the referral: a
        // student who moves comes under the new branch's Supervisors at once.
        List<Guid> referred = await rows.Select(r => r.StudentId).Distinct().ToListAsync(ct);
        Guid[] shown = query.StudentId is null
            ? [.. (await access.SupervisedAsync(referred, query.BranchId, ct)).Select(s => s.Id)]
            : [.. (await access.ReadableAsync(
                [.. (await students.GetAsync(referred, ct)).Where(s => query.BranchId is null || s.BranchId == query.BranchId)], ct)).Readable];
        return await reads.PageAsync(rows.Where(r => shown.Contains(r.StudentId)), query.Page, query.PageSize, ct);
    }
}

internal sealed class ListMyReferralsHandler(DiagnosisDbContext db, DiagnosisAccess access, ReferralReads reads)
    : IQueryHandler<ListMyReferralsQuery, PageResponse<ReferralItem>>
{
    public async Task<Result<PageResponse<ReferralItem>>> HandleAsync(ListMyReferralsQuery query, CancellationToken ct = default)
    {
        Guid me = access.UserId;
        return await reads.PageAsync(
            ReferralReads.Filter(db.Referrals.AsNoTracking().Where(r => r.SentBy == me), query.State, query.StudentId), query.Page, query.PageSize, ct);
    }
}
