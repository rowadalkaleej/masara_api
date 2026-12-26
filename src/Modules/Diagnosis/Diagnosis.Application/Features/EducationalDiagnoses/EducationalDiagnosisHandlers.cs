using BuildingBlocks.Concurrency;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Diagnosis.Application.Features.Sections;
using Diagnosis.Contracts;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

/// <summary>An educational diagnosis, tracked, and what the caller may do with it.</summary>
internal sealed record FoundDiagnosis(EducationalDiagnosis Diagnosis, StudentAccess May);

/// <summary>Reads shared by the handlers. Everyone who reads the student's diagnosis reads it; the Supervisors change it.</summary>
internal sealed class EducationalDiagnosisReads(
    DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people, SectionReads sections, NewlyLinkedReads newlyLinked)
{
    /// <summary>For a reader: 404 for everyone else.</summary>
    public async Task<Result<FoundDiagnosis>> FindAsync(Guid id, CancellationToken ct) =>
        await db.EducationalDiagnoses.SingleOrDefaultAsync(d => d.Id == id, ct) is { } diagnosis
            && await access.ToStudentAsync(diagnosis.StudentId, ct) is var may and not StudentAccess.None
                ? new FoundDiagnosis(diagnosis, may)
                : DiagnosisErrors.DiagnosisNotFound;

    /// <summary>For a reader who has to be a Supervisor of the student: 403 with <paramref name="supervisorOnly"/> for the
    /// others.</summary>
    public async Task<Result<EducationalDiagnosis>> FindAsSupervisorAsync(Guid id, Error supervisorOnly, CancellationToken ct)
    {
        Result<FoundDiagnosis> found = await FindAsync(id, ct);
        return found.IsFailure ? found.Error : found.Value!.May == StudentAccess.Change ? found.Value.Diagnosis : supervisorOnly;
    }

    /// <summary>For a change. The changes of a diagnosis and its sections run one after the other from here to the end of the
    /// command, so what is read here is still true when it is saved.</summary>
    public async Task<Result<EducationalDiagnosis>> FindToChangeAsync(Guid id, uint? expectedVersion, Error supervisorOnly, CancellationToken ct)
    {
        Result<EducationalDiagnosis> found = await FindLockedAsync(id, supervisorOnly, ct);
        return found.IsFailure ? found.Error
            : !found.Value!.IsOpen ? DiagnosisErrors.DiagnosisNotOpen
            : expectedVersion is { } expected && expected != found.Value.Version ? ConcurrencyErrors.Conflict
            : found;
    }

    /// <summary>For the approval, which is final: only the version that was reviewed is approved. Someone who reviewed an
    /// older one is told that, also when the diagnosis is no longer Submitted by now.</summary>
    public async Task<Result<EducationalDiagnosis>> FindToApproveAsync(Guid id, uint? expectedVersion, CancellationToken ct)
    {
        Result<EducationalDiagnosis> found = await FindLockedAsync(id, DiagnosisErrors.DiagnosisSupervisorOnly, ct);
        return found.IsFailure ? found.Error
            : expectedVersion is { } expected && expected != found.Value!.Version ? ConcurrencyErrors.Conflict
            : found.Value!.State != EducationalDiagnosisState.Submitted ? DiagnosisErrors.DiagnosisNotSubmitted
            : expectedVersion is null ? ConcurrencyErrors.Conflict
            : found;
    }

    private async Task<Result<EducationalDiagnosis>> FindLockedAsync(Guid id, Error supervisorOnly, CancellationToken ct)
    {
        // The lock first: a right that is lost before it is held does not count any more.
        await db.LockDiagnosisAsync(id, ct);
        return await FindAsSupervisorAsync(id, supervisorOnly, ct);
    }

    /// <summary>As shown to a Supervisor after a change.</summary>
    public Task<EducationalDiagnosisItem> ItemAsync(EducationalDiagnosis diagnosis, CancellationToken ct) =>
        ItemAsync(new FoundDiagnosis(diagnosis, StudentAccess.Change), ct);

    public async Task<EducationalDiagnosisItem> ItemAsync(FoundDiagnosis found, CancellationToken ct)
    {
        EducationalDiagnosis d = found.Diagnosis;
        ConsentOnFile? consent = await db.Consents.SingleOrDefaultAsync(c => c.EducationalDiagnosisId == d.Id, ct);
        DiagnosisStudent student = (await people.StudentsAsync([d.StudentId], ct))[d.StudentId];
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync([d.StartedBy, d.TellGuardianBy, d.CancelledBy, d.ApprovedBy, consent?.RecordedBy], ct);
        return new EducationalDiagnosisItem(
            d.Id, student, d.Purpose.ToString(), d.State.ToString(), d.ReferralId, d.PreviousDiagnosisId, actors[d.StartedBy], d.StartedAt,
            consent is null ? null : new ConsentOnFileItem(
                consent.ConsentDate, consent.FileName, consent.ContentType, consent.SizeBytes, actors[consent.RecordedBy], consent.RecordedAt),
            d.TellGuardian, d.TellGuardianBy is { } by ? actors[by] : null, d.TellGuardianAt,
            d.SubmittedAt, d.CancelledBy is { } cancelledBy ? actors[cancelledBy] : null, d.CancelledAt, d.CancelReason,
            d.WeakPointLine, d.WeakPointLineOverride is not null,
            await sections.SummariesAsync(d, found.May, ct), found.May == StudentAccess.Change && d.IsOpen,
            found.May == StudentAccess.Change && d.State == EducationalDiagnosisState.Submitted, ResultOf(d, actors),
            found.May == StudentAccess.Change && d.IsOpen ? await newlyLinked.OfAsync(d, ct) : null,
            (await db.HiddenAsync([d.Id], ct)).Count > 0, CanHide: found.May == StudentAccess.Change, d.Version);
    }

    private static DiagnosisResult? ResultOf(EducationalDiagnosis d, IReadOnlyDictionary<Guid, DiagnosisActor> actors) =>
        d.Category is not { } category ? null : new DiagnosisResult(
            SectionReads.NameOf(category), d.Degree, d.Recommendations, d.Outcome!, d.ReviewDate, actors[d.ApprovedBy!.Value], d.ApprovedAt!.Value);
}

internal sealed class GetEducationalDiagnosisHandler(EducationalDiagnosisReads reads) : IQueryHandler<GetEducationalDiagnosisQuery, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(GetEducationalDiagnosisQuery query, CancellationToken ct = default)
    {
        Result<FoundDiagnosis> found = await reads.FindAsync(query.Id, ct);
        return found.IsFailure ? found.Error : await reads.ItemAsync(found.Value!, ct);
    }
}

internal sealed class ListEducationalDiagnosesHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<ListEducationalDiagnosesQuery, IReadOnlyList<EducationalDiagnosisSummary>>
{
    public async Task<Result<IReadOnlyList<EducationalDiagnosisSummary>>> HandleAsync(ListEducationalDiagnosesQuery query, CancellationToken ct = default)
    {
        if (await access.ToStudentAsync(query.StudentId, ct) == StudentAccess.None)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        List<EducationalDiagnosis> diagnoses = await db.EducationalDiagnoses.AsNoTracking().Where(d => d.StudentId == query.StudentId)
            .OrderByDescending(d => d.StartedAt).ThenByDescending(d => d.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(diagnoses.Select(d => (Guid?)d.StartedBy), ct);
        return Result.Success<IReadOnlyList<EducationalDiagnosisSummary>>(
            [.. diagnoses.Select(d => new EducationalDiagnosisSummary(d.Id, d.Purpose.ToString(), d.State.ToString(), d.StartedAt, actors[d.StartedBy]))]);
    }
}

internal sealed class SaveConsentValidator : AbstractValidator<SaveConsentCommand>
{
    public SaveConsentValidator()
    {
        RuleFor(c => c.ConsentDate).NotNull();
        RuleFor(c => c.Content).NotEmpty().OverridePropertyName("file");
    }
}

/// <summary>The type is read from the content, never from the file name, and the file is kept through
/// <see cref="IFileStorage"/> like every other upload.</summary>
internal sealed class SaveConsentHandler(
    DiagnosisDbContext db, EducationalDiagnosisReads reads, DiagnosisAccess access, IFileStorage files, TimeProvider clock)
    : ICommandHandler<SaveConsentCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(SaveConsentCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await reads.FindToChangeAsync(command.Id, command.ExpectedVersion, DiagnosisErrors.DiagnosisSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        EducationalDiagnosis diagnosis = found.Value!;
        if (command.Content.Length > SaveConsentCommand.MaxBytes)
        {
            return DiagnosisErrors.ConsentFileTooLarge;
        }

        if (DocumentContentSniffer.Detect(command.Content.AsSpan(0, Math.Min(command.Content.Length, DocumentContentSniffer.HeaderLength)))
            is not { } contentType)
        {
            return DiagnosisErrors.ConsentFileType;
        }

        // The consent is a row of its own, but the client holds the version of the diagnosis.
        await db.RenewVersionAsync(diagnosis, ct);
        ConsentOnFile? consent = await db.Consents.SingleOrDefaultAsync(c => c.EducationalDiagnosisId == diagnosis.Id, ct);
        if (consent is null)
        {
            consent = ConsentOnFile.For(diagnosis.Id);
            db.Consents.Add(consent);
        }

        string name = Uploads.NameOf(command.FileName, "consent", ConsentOnFile.FileNameMaxLength);
        await db.SaveWithFileAsync(files, command.Content, contentType, key => consent.Record(
            command.ConsentDate!.Value, name, contentType, command.Content.LongLength, key, access.UserId, clock.GetUtcNow()), ct);
        return await reads.ItemAsync(diagnosis, ct);
    }
}

internal sealed class GetConsentFileHandler(DiagnosisDbContext db, EducationalDiagnosisReads reads, IFileStorage files)
    : IQueryHandler<GetConsentFileQuery, ConsentFile>
{
    public async Task<Result<ConsentFile>> HandleAsync(GetConsentFileQuery query, CancellationToken ct = default)
    {
        Result<FoundDiagnosis> found = await reads.FindAsync(query.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ConsentOnFile? consent = await db.Consents.AsNoTracking().SingleOrDefaultAsync(c => c.EducationalDiagnosisId == query.Id, ct);
        return consent is not null && await files.OpenReadAsync(consent.StorageKey, ct) is { } stored
            ? new ConsentFile(stored.Content, consent.ContentType, consent.FileName)
            : DiagnosisErrors.ConsentNotFound;
    }
}

internal sealed class ChooseTellGuardianValidator : AbstractValidator<ChooseTellGuardianCommand>
{
    public ChooseTellGuardianValidator() => RuleFor(c => c.TellGuardian).NotNull();
}

/// <summary>The Supervisor's choice for this diagnosis: only a "yes" sends anything.</summary>
internal sealed class ChooseTellGuardianHandler(DiagnosisDbContext db, EducationalDiagnosisReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<ChooseTellGuardianCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(ChooseTellGuardianCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await reads.FindToChangeAsync(command.Id, command.ExpectedVersion, DiagnosisErrors.DiagnosisSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        EducationalDiagnosis diagnosis = found.Value!;
        bool tell = command.TellGuardian!.Value;
        DateTimeOffset now = clock.GetUtcNow();
        Result chosen = diagnosis.ChooseTellGuardian(tell, access.UserId, now);
        if (chosen.IsFailure)
        {
            return chosen.Error;
        }

        if (tell)
        {
            db.Outbox().Enqueue(new GuardianToldOfEducationalDiagnosis(Guid.CreateVersion7(), now, diagnosis.Id, diagnosis.StudentId));
        }

        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(diagnosis, ct);
    }
}

/// <summary>The weak-point line of this diagnosis alone. The weak points follow it at the next read, also in a signed section;
/// its proposals stay as they were signed.</summary>
internal sealed class SetWeakPointLineHandler(DiagnosisDbContext db, EducationalDiagnosisReads reads)
    : ICommandHandler<SetWeakPointLineCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(SetWeakPointLineCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await reads.FindToChangeAsync(command.Id, command.ExpectedVersion, DiagnosisErrors.DiagnosisSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Result changed = found.Value!.OverrideWeakPointLine(command.Line);
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(found.Value, ct);
    }
}

internal sealed class CancelEducationalDiagnosisValidator : AbstractValidator<CancelEducationalDiagnosisCommand>
{
    public CancelEducationalDiagnosisValidator() => RuleFor(c => c.Reason).MaximumLength(EducationalDiagnosis.CancelReasonMaxLength);
}

/// <summary>The due date that the start of this diagnosis cleared comes back, unless a Supervisor changed it since.</summary>
internal sealed class CancelEducationalDiagnosisHandler(
    DiagnosisDbContext db, EducationalDiagnosisReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<CancelEducationalDiagnosisCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(CancelEducationalDiagnosisCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await reads.FindToChangeAsync(command.Id, command.ExpectedVersion, DiagnosisErrors.DiagnosisSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        DateTimeOffset now = clock.GetUtcNow();
        Result cancelled = found.Value!.Cancel(command.Reason, access.UserId, now);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
        }

        if (await db.ReDiagnosisDueDates.SingleOrDefaultAsync(d => d.ClearedForDiagnosisId == command.Id, ct) is { } due)
        {
            due.BringBack(access.UserId, now);
        }

        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, found.Value.StudentId));
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(found.Value, ct);
    }
}
