using BuildingBlocks.Messaging;
using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Sections;

/// <summary>What the caller has to fill. Only for the students whose care team they are on now.</summary>
internal sealed class ListMySectionsHandler(DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory directory)
    : IQueryHandler<ListMySectionsQuery, IReadOnlyList<MySection>>
{
    public async Task<Result<IReadOnlyList<MySection>>> HandleAsync(ListMySectionsQuery query, CancellationToken ct = default)
    {
        Guid me = access.UserId;
        var given = await db.Sections.AsNoTracking().Where(s => s.AssigneeId == me && s.State != SectionState.Signed)
            .Join(db.OpenEducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (s, d) => new
            {
                s.Id,
                s.EducationalDiagnosisId,
                Discipline = new CatalogName(s.DisciplineId, s.DisciplineCode, s.DisciplineNameAr, s.DisciplineNameEn),
                d.StudentId,
                s.State,
                s.ReturnReason,
                s.ReturnedAt,
                AssignedAt = s.AssignedAt!.Value,
            }).ToListAsync(ct);
        var students = (await directory.GetAsync(given.Select(g => g.StudentId), ct)).ToDictionary(s => s.Id);
        IReadOnlyDictionary<Guid, TeacherOrSpecialist> onTeam = await access.CareTeamsOfCallerAsync(students.Values, ct);
        return Result.Success<IReadOnlyList<MySection>>(
        [
            .. given.Where(g => onTeam.ContainsKey(g.StudentId)).Select(g => new MySection(
                    g.Id, g.EducationalDiagnosisId, g.Discipline, PeopleReads.NameOf(students[g.StudentId]), g.State.ToString(),
                    g.State == SectionState.Returned ? g.ReturnReason : null,
                    g.State == SectionState.Returned && g.ReturnedAt > g.AssignedAt ? g.ReturnedAt.Value : g.AssignedAt))
                .OrderByDescending(s => s.State == nameof(SectionState.Returned)).ThenBy(s => s.Since).ThenBy(s => s.SectionId),
        ]);
    }
}

/// <summary>The sections that wait for a new assignee, those given the longest ago first.</summary>
internal sealed class ListSectionsToReassignHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<ListSectionsToReassignQuery, IReadOnlyList<SectionToReassign>>
{
    public async Task<Result<IReadOnlyList<SectionToReassign>>> HandleAsync(ListSectionsToReassignQuery query, CancellationToken ct = default)
    {
        if (!await access.SupervisesAnyoneAsync(ct))
        {
            return Result.Success<IReadOnlyList<SectionToReassign>>([]);
        }

        var given = await db.Sections.AsNoTracking().Where(s => s.AssigneeId != null && s.State != SectionState.Signed)
            .Join(db.OpenEducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (s, d) => new
            {
                s.Id,
                s.EducationalDiagnosisId,
                Discipline = new CatalogName(s.DisciplineId, s.DisciplineCode, s.DisciplineNameAr, s.DisciplineNameEn),
                d.StudentId,
                AssigneeId = s.AssigneeId!.Value,
                s.AssignedAt,
            }).OrderBy(g => g.AssignedAt).ThenBy(g => g.Id).ToListAsync(ct);
        var students = (await access.SupervisedAsync([.. given.Select(g => g.StudentId).Distinct()], null, ct)).ToDictionary(s => s.Id);
        given.RemoveAll(g => !students.ContainsKey(g.StudentId));
        IReadOnlySet<(Guid Student, Guid User)> there =
            await access.OnCareTeamsAsync([.. given.Select(g => (g.StudentId, g.AssigneeId))], students.Values, ct);
        given.RemoveAll(g => there.Contains((g.StudentId, g.AssigneeId)));
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(given.Select(g => (Guid?)g.AssigneeId), ct);
        return Result.Success<IReadOnlyList<SectionToReassign>>(
        [
            .. given.Select(g => new SectionToReassign(
                g.Id, g.EducationalDiagnosisId, g.Discipline, PeopleReads.NameOf(students[g.StudentId]), actors[g.AssigneeId])),
        ]);
    }
}
