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
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

internal sealed class ReDiagnosisReads(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
{
    /// <summary>The diagnosis a re-diagnosis of the student starts from, for a Supervisor.</summary>
    public async Task<Result<EducationalDiagnosis>> FindLastApprovedAsync(Guid studentId, CancellationToken ct)
    {
        StudentAccess may = await access.ToStudentAsync(studentId, ct);
        if (may != StudentAccess.Change)
        {
            return may == StudentAccess.None ? DiagnosisErrors.StudentNotFound : DiagnosisErrors.DiagnosisSupervisorOnly;
        }

        return await db.EducationalDiagnoses.AsNoTracking()
            .Where(d => d.StudentId == studentId && d.State == EducationalDiagnosisState.Approved)
            .OrderByDescending(d => d.ApprovedAt).ThenByDescending(d => d.Id).FirstOrDefaultAsync(ct) is { } last ? last : DiagnosisErrors.NoApprovedDiagnosis;
    }

    /// <summary>The diagnosis of the student that is In progress or Submitted.</summary>
    public Task<Guid?> OpenIdAsync(Guid studentId, CancellationToken ct) =>
        db.OpenEducationalDiagnoses.Where(d => d.StudentId == studentId).Select(d => (Guid?)d.Id).SingleOrDefaultAsync(ct);

    /// <summary>For the page of a student who has an approved diagnosis.</summary>
    public async Task<ReDiagnosis> OfStudentAsync(Guid studentId, StudentAccess may, CancellationToken ct)
    {
        ReDiagnosisDueDate? due = await db.ReDiagnosisDueDates.AsNoTracking().SingleOrDefaultAsync(d => d.StudentId == studentId, ct);
        bool canStart = may == StudentAccess.Change && await OpenIdAsync(studentId, ct) is null;
        return due?.DueOn is null
            ? new ReDiagnosis(canStart, null, null, null, due?.Version)
            : new ReDiagnosis(canStart, due.DueOn, (await people.ActorsAsync([due.SetBy], ct))[due.SetBy], due.SetAt, due.Version);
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
            await reads.OpenIdAsync(query.StudentId, ct));
    }
}

/// <summary>The date the Supervisors want to be reminded on. <see cref="ReDiagnosisRemindersJob"/> does that.</summary>
internal sealed class SetReDiagnosisDueDateHandler(
    DiagnosisDbContext db, ReDiagnosisReads reads, DiagnosisAccess access, TodayReads today, TimeProvider clock)
    : ICommandHandler<SetReDiagnosisDueDateCommand, ReDiagnosis>
{
    public async Task<Result<ReDiagnosis>> HandleAsync(SetReDiagnosisDueDateCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> last = await reads.FindLastApprovedAsync(command.StudentId, ct);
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

        due.Set(command.DueOn, access.UserId, clock.GetUtcNow());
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

/// <summary>Starts a new diagnosis with the sections of the last approved one, which stays as it is. From here on it is filled,
/// signed and approved like a first diagnosis.</summary>
internal sealed class StartReDiagnosisHandler(
    DiagnosisDbContext db, ReDiagnosisReads reads, EducationalDiagnosisReads diagnoses, ChecklistOfferReads checklists, OfferReads offer,
    SectionAssignmentWrites assignment, DiagnosisAccess access, TimeProvider clock) : ICommandHandler<StartReDiagnosisCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(StartReDiagnosisCommand command, CancellationToken ct = default)
    {
        // Asked first: an open diagnosis that is approved in between is then found as the last approved one.
        bool isOpen = await reads.OpenIdAsync(command.StudentId, ct) is not null;
        Result<EducationalDiagnosis> found = await reads.FindLastApprovedAsync(command.StudentId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (isOpen)
        {
            return DiagnosisErrors.DiagnosisAlreadyOpen;
        }

        EducationalDiagnosis last = found.Value!;
        List<DiagnosisSection> sections = await SectionReads.OfDiagnoses(db.Sections.AsNoTracking(), [last.Id]).ToListAsync(ct);
        HashSet<Guid> renewed = [.. command.UseNewVersionOf!];
        if (!renewed.IsSubsetOf(sections.SelectMany(s => s.Checklists).Select(c => c.ChecklistId)))
        {
            return DiagnosisErrors.ChecklistNotUsed;
        }

        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyDictionary<Guid, PickedChecklist> newVersions = await NewVersionsAsync(sections, renewed, now, ct);
        var diagnosis = EducationalDiagnosis.StartAgain(last, access.UserId, now);
        db.EducationalDiagnoses.Add(diagnosis);
        Result copied = await CopyAsync(sections, diagnosis, newVersions, now, ct);
        if (copied.IsFailure)
        {
            return copied.Error;
        }

        if (await db.ReDiagnosisDueDates.SingleOrDefaultAsync(d => d.StudentId == command.StudentId && d.DueOn != null, ct) is { } due)
        {
            due.Set(null, access.UserId, now);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another diagnosis of the student was started at the same moment.
            return DiagnosisErrors.DiagnosisAlreadyOpen;
        }

        return await diagnoses.ItemAsync(diagnosis, ct);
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

    /// <summary>The sections stay with those who had them and are still on the care team; the Supervisors fill the others.</summary>
    private async Task<Result> CopyAsync(
        IReadOnlyCollection<DiagnosisSection> sections, EducationalDiagnosis diagnosis, IReadOnlyDictionary<Guid, PickedChecklist> newVersions,
        DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlySet<(Guid Student, Guid User)> onCareTeam = await access.OnCareTeamsAsync(
            [.. sections.Select(s => s.AssigneeId).OfType<Guid>().Distinct().Select(a => (diagnosis.StudentId, a))], ct);
        foreach ((int place, DiagnosisSection section) in sections.Index())
        {
            // A moment apart, because sections are shown in the order they were picked.
            DiagnosisSection copy = section.CopyTo(diagnosis.Id, newVersions, access.UserId, now.AddMicroseconds(place));
            db.Sections.Add(copy);
            Guid? assignee = section.AssigneeId is { } had && onCareTeam.Contains((diagnosis.StudentId, had)) ? had : null;
            Result given = await assignment.GiveAsync(copy, diagnosis.StudentId, assignee, ct);
            if (given.IsFailure)
            {
                return given;
            }
        }

        return Result.Success();
    }
}
