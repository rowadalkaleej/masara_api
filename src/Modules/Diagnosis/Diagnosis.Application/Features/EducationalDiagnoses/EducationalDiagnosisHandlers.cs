using BuildingBlocks.Concurrency;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

/// <summary>Reads shared by the handlers. Only the student's Supervisors reach an educational diagnosis for now.</summary>
internal sealed class EducationalDiagnosisReads(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
{
    /// <summary>The diagnosis, tracked, when the caller supervises its student.</summary>
    public async Task<EducationalDiagnosis?> FindAsync(Guid id, CancellationToken ct) =>
        await db.EducationalDiagnoses.SingleOrDefaultAsync(d => d.Id == id, ct) is { } diagnosis
            && await access.SupervisesAsync(diagnosis.StudentId, ct) ? diagnosis : null;

    public async Task<EducationalDiagnosisItem> ItemAsync(EducationalDiagnosis d, CancellationToken ct)
    {
        ConsentOnFile? consent = await db.Consents.SingleOrDefaultAsync(c => c.EducationalDiagnosisId == d.Id, ct);
        DiagnosisStudent student = (await people.StudentsAsync([d.StudentId], ct))[d.StudentId];
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync([d.StartedBy, d.TellGuardianBy, consent?.RecordedBy], ct);
        return new EducationalDiagnosisItem(
            d.Id, student, d.Purpose.ToString(), d.State.ToString(), d.ReferralId, actors[d.StartedBy], d.StartedAt,
            consent is null ? null : new ConsentOnFileItem(
                consent.ConsentDate, consent.FileName, consent.ContentType, consent.SizeBytes, actors[consent.RecordedBy], consent.RecordedAt),
            d.TellGuardian, d.TellGuardianBy is { } by ? actors[by] : null, d.TellGuardianAt, d.Version);
    }
}

internal sealed class GetEducationalDiagnosisHandler(EducationalDiagnosisReads reads) : IQueryHandler<GetEducationalDiagnosisQuery, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(GetEducationalDiagnosisQuery query, CancellationToken ct = default) =>
        await reads.FindAsync(query.Id, ct) is { } diagnosis ? await reads.ItemAsync(diagnosis, ct) : DiagnosisErrors.DiagnosisNotFound;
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
        if (await reads.FindAsync(command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        if (command.ExpectedVersion is { } expected && expected != diagnosis.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (command.Content.Length > SaveConsentCommand.MaxBytes)
        {
            return DiagnosisErrors.ConsentFileTooLarge;
        }

        if (DocumentContentSniffer.Detect(command.Content.AsSpan(0, Math.Min(command.Content.Length, DocumentContentSniffer.HeaderLength)))
            is not { } contentType)
        {
            return DiagnosisErrors.ConsentFileType;
        }

        // The consent is a row of its own, but the client holds the version of the diagnosis: writing that row, with
        // nothing changed in it, gives it a new version, and makes a second Supervisor saving at the same moment lose here.
        if (await db.EducationalDiagnoses.Where(d => d.Id == diagnosis.Id && d.Version == diagnosis.Version)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.StudentId, d => d.StudentId), ct) == 0)
        {
            return ConcurrencyErrors.Conflict;
        }

        await db.Entry(diagnosis).ReloadAsync(ct);
        ConsentOnFile? consent = await db.Consents.SingleOrDefaultAsync(c => c.EducationalDiagnosisId == diagnosis.Id, ct);
        if (consent is null)
        {
            consent = ConsentOnFile.For(diagnosis.Id);
            db.Consents.Add(consent);
        }

        string name = Path.GetFileName(command.FileName ?? string.Empty).Trim();
        name = name.Length == 0 ? "consent" : name[..Math.Min(name.Length, ConsentOnFile.FileNameMaxLength)];
        using MemoryStream content = new(command.Content, writable: false);
        string key = await files.SaveAsync(content, contentType, ct);
        consent.Record(command.ConsentDate!.Value, name, contentType, command.Content.LongLength, key, access.UserId, clock.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await files.DeleteAsync(key, CancellationToken.None);
            throw;
        }

        return await reads.ItemAsync(diagnosis, ct);
    }
}

internal sealed class GetConsentFileHandler(DiagnosisDbContext db, EducationalDiagnosisReads reads, IFileStorage files)
    : IQueryHandler<GetConsentFileQuery, ConsentFile>
{
    public async Task<Result<ConsentFile>> HandleAsync(GetConsentFileQuery query, CancellationToken ct = default)
    {
        if (await reads.FindAsync(query.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        ConsentOnFile? consent = await db.Consents.AsNoTracking().SingleOrDefaultAsync(c => c.EducationalDiagnosisId == diagnosis.Id, ct);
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
        if (await reads.FindAsync(command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        if (command.ExpectedVersion is { } expected && expected != diagnosis.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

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
