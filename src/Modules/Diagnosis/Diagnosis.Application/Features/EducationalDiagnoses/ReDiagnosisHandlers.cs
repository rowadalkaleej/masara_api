using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Catalog.Contracts.Checklists;
using Diagnosis.Application.Features.Sections;
using Diagnosis.Contracts;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.GuardianView;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

internal sealed class ReDiagnosisReads(DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory students, PeopleReads people)
{
    /// <summary>The diagnosis a re-diagnosis of the student starts from, for a Supervisor.</summary>
    public async Task<Result<EducationalDiagnosis>> FindLastApprovedAsync(Guid studentId, CancellationToken ct)
    {
        StudentAccess may = await access.ToStudentAsync(studentId, ct);
        if (may != StudentAccess.Change)
        {
            return may == StudentAccess.None ? DiagnosisErrors.StudentNotFound : DiagnosisErrors.DiagnosisSupervisorOnly;
        }

        return await db.LatestApprovedDiagnoses.AsNoTracking().SingleOrDefaultAsync(d => d.StudentId == studentId, ct) is { } last
            ? last : DiagnosisErrors.NoApprovedDiagnosis;
    }

    /// <summary>The same for a change, which is made only for an applicant or an enrolled student.</summary>
    public async Task<Result<EducationalDiagnosis>> FindLastApprovedToChangeAsync(Guid studentId, CancellationToken ct)
    {
        Result<EducationalDiagnosis> found = await FindLastApprovedAsync(studentId, ct);
        return found.IsSuccess && !await IsApplicantOrEnrolledAsync(studentId, ct) ? DiagnosisErrors.StudentLeft : found;
    }

    private async Task<bool> IsApplicantOrEnrolledAsync(Guid studentId, CancellationToken ct) =>
        (await students.GetAsync([studentId], ct)).SingleOrDefault() is { IsApplicantOrEnrolled: true };

    /// <summary>The diagnosis of the student that is In progress or Submitted.</summary>
    public Task<Guid?> OpenIdAsync(Guid studentId, CancellationToken ct) =>
        db.OpenEducationalDiagnoses.Where(d => d.StudentId == studentId).Select(d => (Guid?)d.Id).SingleOrDefaultAsync(ct);

    /// <summary>For the page of a student who has an approved diagnosis.</summary>
    public async Task<ReDiagnosisPlan> OfStudentAsync(Guid studentId, StudentAccess may, CancellationToken ct)
    {
        ReDiagnosisDueDate? due = await db.ReDiagnosisDueDates.AsNoTracking().SingleOrDefaultAsync(d => d.StudentId == studentId, ct);
        bool canStart = may == StudentAccess.Change && await OpenIdAsync(studentId, ct) is null && await IsApplicantOrEnrolledAsync(studentId, ct);
        return due?.DueOn is null
            ? new ReDiagnosisPlan(canStart, null, null, null, due?.Version)
            : new ReDiagnosisPlan(canStart, due.DueOn, (await people.ActorsAsync([due.SetBy], ct))[due.SetBy], due.SetAt, due.Version);
    }
}

internal sealed class GetReDiagnosisOptionsHandler(DiagnosisDbContext db, ReDiagnosisReads reads, ChecklistOfferReads checklists)
    : IQueryHandler<GetReDiagnosisOptionsQuery, ReDiagnosisOptions>
{
    public async Task<Result<ReDiagnosisOptions>> HandleAsync(GetReDiagnosisOptionsQuery query, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await reads.FindLastApprovedAsync(query.StudentId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        EducationalDiagnosis last = found.Value!;
        List<DiagnosisSection> sections = await SectionReads.OfDiagnoses(db.Sections.AsNoTracking(), [last.Id]).ToListAsync(ct);
        IReadOnlyDictionary<Guid, SectionChecklistOption> newer = await checklists.NewerAsync(sections, ct);
        return new ReDiagnosisOptions(
            last.Id, last.ApprovedAt!.Value,
            [
                .. sections.SelectMany(s => s.Checklists.OrderBy(c => c.AddedAt).ThenBy(c => c.Id)).DistinctBy(c => c.ChecklistId)
                    .Select(c => new ReDiagnosisChecklist(
                        c.ChecklistId, new ChecklistName(c.NameAr, c.NameEn), c.VersionNumber, newer.GetValueOrDefault(c.ChecklistId)?.VersionNumber)),
            ],
            await reads.OpenIdAsync(query.StudentId, ct),
            (await db.HiddenAsync([.. sections.Select(s => s.Id)], ct)).Count > 0);
    }
}

/// <summary>The date the Supervisors want to be reminded on. <see cref="ReDiagnosisRemindersJob"/> does that.</summary>
internal sealed class SetReDiagnosisDueDateHandler(
    DiagnosisDbContext db, ReDiagnosisReads reads, DiagnosisAccess access, TodayReads today, TimeProvider clock)
    : ICommandHandler<SetReDiagnosisDueDateCommand, ReDiagnosisPlan>
{
    public async Task<Result<ReDiagnosisPlan>> HandleAsync(SetReDiagnosisDueDateCommand command, CancellationToken ct = default)
    {
        // The date of a student who left can still be taken back.
        Result<EducationalDiagnosis> last = command.DueOn is null
            ? await reads.FindLastApprovedAsync(command.StudentId, ct)
            : await reads.FindLastApprovedToChangeAsync(command.StudentId, ct);
        if (last.IsFailure)
        {
            return last.Error;
        }

        // No version means the client saw that no date was ever set. If one was since, it must not be lost.
        ReDiagnosisDueDate? due = await db.ReDiagnosisDueDates.SingleOrDefaultAsync(d => d.StudentId == command.StudentId, ct);
        if (command.ExpectedVersion != due?.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (command.DueOn < await today.ForStudentAsync(command.StudentId, ct))
        {
            return DiagnosisErrors.DueDateInPast;
        }

        if (due is null)
        {
            due = ReDiagnosisDueDate.For(command.StudentId);
            db.ReDiagnosisDueDates.Add(due);
        }

        DateTimeOffset now = clock.GetUtcNow();
        due.Set(command.DueOn, access.UserId, now);
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, command.StudentId));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first dates at once.
            return ConcurrencyErrors.Conflict;
        }

        return await reads.OfStudentAsync(command.StudentId, StudentAccess.Change, ct);
    }
}

internal sealed class StartReDiagnosisValidator : AbstractValidator<StartReDiagnosisCommand>
{
    public StartReDiagnosisValidator() => RuleFor(c => c.UseNewVersionOf).NotNull();
}

/// <summary>When a Supervisor decides, without a referral.</summary>
internal sealed class StartReDiagnosisHandler(
    DiagnosisDbContext db, ReDiagnosisReads reads, EducationalDiagnosisReads diagnoses, ReDiagnosisWrites reDiagnoses)
    : ICommandHandler<StartReDiagnosisCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(StartReDiagnosisCommand command, CancellationToken ct = default)
    {
        // Asked first: an open diagnosis that is approved in between is then found as the last approved one.
        bool isOpen = await reads.OpenIdAsync(command.StudentId, ct) is not null;
        Result<EducationalDiagnosis> found = await reads.FindLastApprovedToChangeAsync(command.StudentId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (isOpen)
        {
            return DiagnosisErrors.DiagnosisAlreadyOpen;
        }

        Result<EducationalDiagnosis> started = await reDiagnoses.StartAsync(found.Value!, referralId: null, command.UseNewVersionOf!, ct);
        if (started.IsFailure)
        {
            return started.Error;
        }

        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), started.Value!.StartedAt, command.StudentId));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another diagnosis of the student was started at the same moment.
            return DiagnosisErrors.DiagnosisAlreadyOpen;
        }

        return await diagnoses.ItemAsync(started.Value, ct);
    }
}

/// <summary>Starts a new diagnosis with the sections of the last approved one, which stays as it is. From here on it is filled,
/// signed and approved like a first diagnosis. A section that is hidden from the guardian there is hidden here too, and nobody is
/// told. The same for a Supervisor who decides so and for an accepted referral.</summary>
internal sealed class ReDiagnosisWrites(
    DiagnosisDbContext db, ChecklistOfferReads checklists, OfferReads offer, SectionAssignmentWrites assignment, DiagnosisAccess access, TimeProvider clock)
{
    /// <summary>The handler has checked that the student has no open diagnosis, and saves.</summary>
    /// <param name="referralId">Null without a referral.</param>
    /// <param name="useNewVersionOf">The checklists to take in the version the catalog has now.</param>
    public async Task<Result<EducationalDiagnosis>> StartAsync(
        EducationalDiagnosis last, Guid? referralId, IReadOnlyCollection<Guid> useNewVersionOf, CancellationToken ct)
    {
        List<DiagnosisSection> sections = await SectionReads.OfDiagnoses(db.Sections.AsNoTracking(), [last.Id]).ToListAsync(ct);
        HashSet<Guid> renewed = [.. useNewVersionOf];
        if (!renewed.IsSubsetOf(sections.SelectMany(s => s.Checklists).Select(c => c.ChecklistId)))
        {
            return DiagnosisErrors.ChecklistNotUsed;
        }

        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyDictionary<Guid, PickedChecklist> newVersions = await NewVersionsAsync(sections, renewed, now, ct);
        var diagnosis = EducationalDiagnosis.StartAgain(last, referralId, access.UserId, now);
        db.EducationalDiagnoses.Add(diagnosis);
        (DiagnosisSection Copy, Guid? Had)[] copies =
        [
            // A moment apart, because sections are shown in the order they were picked.
            .. sections.Index().Select(s => (s.Item.CopyTo(diagnosis.Id, newVersions, access.UserId, now.AddMicroseconds(s.Index)), s.Item.AssigneeId)),
        ];
        db.Sections.AddRange(copies.Select(c => c.Copy));
        IReadOnlySet<Guid> hidden = await db.HiddenAsync([.. sections.Select(s => s.Id)], ct);
        db.HiddenParts.AddRange(
            sections.Zip(copies).Where(s => hidden.Contains(s.First.Id)).Select(s => HiddenPart.Section(s.Second.Copy.Id, access.UserId, now)));
        await assignment.GiveAgainAsync(copies, last.StudentId, ct);
        if (await db.ReDiagnosisDueDates.SingleOrDefaultAsync(d => d.StudentId == last.StudentId && d.DueOn != null, ct) is { } due)
        {
            due.ClearFor(diagnosis.Id, access.UserId, now);
        }

        return diagnosis;
    }

    /// <summary>Those of the asked checklists that have a newer version. The others stay in the version they had.</summary>
    private async Task<IReadOnlyDictionary<Guid, PickedChecklist>> NewVersionsAsync(
        IReadOnlyCollection<DiagnosisSection> sections, HashSet<Guid> asked, DateTimeOffset now, CancellationToken ct)
    {
        Dictionary<Guid, PickedChecklist> read = [];
        if (asked.Count == 0)
        {
            return read;
        }

        // As when a checklist is added to a section: kept before it is read, and the catalog is told, so that the version stays.
        await offer.KeepAsync(asked, ct);
        foreach ((Guid id, SectionChecklistOption newer) in await checklists.NewerAsync(sections, ct))
        {
            if (asked.Contains(id))
            {
                PickedChecklist checklist = await checklists.ReadAsync(newer, ct);
                await offer.KeepAsync([.. checklist.Items.Select(i => i.Item.Id), .. checklist.Items.Select(i => i.Item.SkillArea.Id)], ct);
                db.Outbox().Enqueue(new DiagnosisStartedWithChecklist(Guid.CreateVersion7(), now, checklist.Id, checklist.VersionNumber));
                read.Add(id, checklist);
            }
        }

        return read;
    }
}
