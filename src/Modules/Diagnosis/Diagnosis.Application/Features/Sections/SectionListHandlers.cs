using BuildingBlocks.Messaging;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Sections;

/// <summary>What the caller has to fill. Only for the students whose care team they are on now.</summary>
internal sealed class ListMySectionsHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<ListMySectionsQuery, IReadOnlyList<MySection>>
{
    public async Task<Result<IReadOnlyList<MySection>>> HandleAsync(ListMySectionsQuery query, CancellationToken ct = default)
    {
        Guid me = access.UserId;
        var given = await db.Sections.AsNoTracking().Where(s => s.AssigneeId == me && s.State != SectionState.Signed)
            .Join(db.OpenEducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (s, d) => new { Section = s, d.StudentId }).ToListAsync(ct);
        IReadOnlyDictionary<Guid, TeacherOrSpecialist> onTeam = await access.CareTeamsOfCallerAsync([.. given.Select(g => g.StudentId).Distinct()], ct);
        given.RemoveAll(g => !onTeam.ContainsKey(g.StudentId));
        IReadOnlyDictionary<Guid, DiagnosisStudent> students = await people.StudentsAsync(given.Select(g => g.StudentId).Distinct(), ct);
        return Result.Success<IReadOnlyList<MySection>>(
        [
            .. given.Select(g => new MySection(
                    g.Section.Id, g.Section.EducationalDiagnosisId, SectionReads.DisciplineOf(g.Section), students[g.StudentId], g.Section.State.ToString(),
                    g.Section.State == SectionState.Returned ? g.Section.ReturnReason : null, Since(g.Section)))
                .OrderByDescending(s => s.State == nameof(SectionState.Returned)).ThenBy(s => s.Since).ThenBy(s => s.SectionId),
        ]);
    }

    private static DateTimeOffset Since(DiagnosisSection section) =>
        section.State == SectionState.Returned && section.ReturnedAt > section.AssignedAt ? section.ReturnedAt.Value : section.AssignedAt!.Value;
}

/// <summary>The sections that wait for a new assignee, those given the longest ago first.</summary>
internal sealed class ListSectionsToReassignHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<ListSectionsToReassignQuery, IReadOnlyList<SectionToReassign>>
{
    public async Task<Result<IReadOnlyList<SectionToReassign>>> HandleAsync(ListSectionsToReassignQuery query, CancellationToken ct = default)
    {
        var given = await db.Sections.AsNoTracking().Where(s => s.AssigneeId != null && s.State != SectionState.Signed)
            .Join(db.OpenEducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (s, d) => new { Section = s, d.StudentId })
            .OrderBy(g => g.Section.AssignedAt).ThenBy(g => g.Section.Id).ToListAsync(ct);
        var supervised = (await access.SupervisedAsync([.. given.Select(g => g.StudentId).Distinct()], null, ct)).ToHashSet();
        given.RemoveAll(g => !supervised.Contains(g.StudentId));
        IReadOnlySet<(Guid Student, Guid User)> there =
            await access.OnCareTeamsAsync([.. given.Select(g => (g.StudentId, g.Section.AssigneeId!.Value))], ct);
        given.RemoveAll(g => there.Contains((g.StudentId, g.Section.AssigneeId!.Value)));
        IReadOnlyDictionary<Guid, DiagnosisStudent> students = await people.StudentsAsync(given.Select(g => g.StudentId).Distinct(), ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(given.Select(g => g.Section.AssigneeId), ct);
        return Result.Success<IReadOnlyList<SectionToReassign>>(
        [
            .. given.Select(g => new SectionToReassign(
                g.Section.Id, g.Section.EducationalDiagnosisId, SectionReads.DisciplineOf(g.Section), students[g.StudentId], actors[g.Section.AssigneeId!.Value])),
        ]);
    }
}
