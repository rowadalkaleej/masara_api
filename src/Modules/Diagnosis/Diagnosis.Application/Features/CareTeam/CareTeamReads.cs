using BuildingBlocks.Definitions;
using BuildingBlocks.Pagination;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain.CareTeam;
using Diagnosis.Infrastructure.Persistence;
using Education.Contracts.Teaching;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Diagnosis.Application.Features.CareTeam;

/// <summary>The care team of one student now.</summary>
/// <param name="Members">The longest on it first.</param>
/// <param name="Covered">The specializations its members hold. Someone who no longer works in the student's branch has no
/// access, so they cover nothing.</param>
internal sealed record CareTeamNow(IReadOnlyList<CareTeamMember> Members, IReadOnlyList<CatalogName> Required, IReadOnlySet<Guid> Covered);

/// <summary>Care teams as the API shows them. The number of students does not change the number of queries.</summary>
internal sealed class CareTeamReads(
    DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people, CatalogBasisReads basis, IRequiredSpecializationDirectory catalog, ITeacherDirectory teachers,
    IDefinitionDirectory definitions, IUserDirectory users)
{
    public async Task<CareTeamPage> PageAsync(Guid studentId, StudentAccess may, CancellationToken ct)
    {
        DiagnosisStudent student = (await people.StudentsAsync([studentId], ct))[studentId];
        CareTeamAdding adding = await access.CareTeamAddingAsync(student.BranchId, may, ct);
        CareTeamNow team = (await NowAsync([student], ct))[studentId];
        IReadOnlyDictionary<Guid, IReadOnlyList<CatalogName>> held = await SpecializationsAsync([.. team.Members.Select(m => m.UserId)], ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(team.Members.SelectMany(m => new Guid?[] { m.UserId, m.AddedBy }), ct);
        return new CareTeamPage(
            student, adding == CareTeamAdding.Anyone, adding != CareTeamAdding.Nobody, may == StudentAccess.Change,
            [.. team.Members.Select(m => new CareTeamMemberItem(
                actors[m.UserId], held[m.UserId], team.Required.Count > 0 && !Matches(team.Required, held[m.UserId]), actors[m.AddedBy], m.AddedAt))],
            [.. team.Required.Select(r => new RequiredSpecialization(r, team.Covered.Contains(r.Id)))]);
    }

    public async Task<IReadOnlyDictionary<Guid, CareTeamNow>> NowAsync(IReadOnlyCollection<DiagnosisStudent> students, CancellationToken ct)
    {
        Guid[] ids = [.. students.Select(s => s.Id)];
        ILookup<Guid, CareTeamMember> members = (await db.CareTeamMembers.AsNoTracking().Where(m => ids.Contains(m.StudentId) && m.RemovedAt == null)
            .OrderBy(m => m.AddedAt).ThenBy(m => m.Id).ToListAsync(ct)).ToLookup(m => m.StudentId);
        Guid[] userIds = [.. members.SelectMany(m => m).Select(m => m.UserId).Distinct()];
        HashSet<(Guid Branch, Guid User)> working =
            [.. (await users.GetTeachersAndSpecialistsAsync(students.Select(s => s.BranchId), userIds, ct)).Select(w => (w.BranchId, w.UserId))];
        ILookup<Guid, Guid> held = (await teachers.GetSpecializationsAsync(userIds, ct))
            .SelectMany(t => t.SpecializationIds, (t, id) => (t.UserId, Id: id)).ToLookup(t => t.UserId, t => t.Id);
        IReadOnlyDictionary<Guid, IReadOnlyList<CatalogName>> required = await RequiredAsync(ids, ct);
        return students.ToDictionary(s => s.Id, s => new CareTeamNow(
            [.. members[s.Id]], required.GetValueOrDefault(s.Id, []),
            members[s.Id].Where(m => working.Contains((s.BranchId, m.UserId))).SelectMany(m => held[m.UserId]).ToHashSet()));
    }

    /// <summary>The teachers and specialists of the student's branch without those of <paramref name="except"/>: the matching
    /// ones first, then by name, at most <see cref="ListCareTeamCandidatesQuery.Max"/>.</summary>
    public async Task<IReadOnlyList<CareTeamCandidate>> StaffAsync(
        StudentSummary student, string? search, string? sort, IReadOnlyCollection<Guid> except, CancellationToken ct)
    {
        IEnumerable<Guid> staff = (await users.GetTeachersAndSpecialistsAsync([student.BranchId], ct: ct)).Select(s => s.UserId).Except(except);
        string sought = search?.Trim() ?? string.Empty;
        UserSummary[] found = [.. (await users.GetManyAsync(staff, ct))
            .Where(u => sought.Length == 0 || Has(u.FullName, sought) || Has(u.FullNameEn, sought) || Has(u.EmployeeCode, sought))];

        IReadOnlyList<CatalogName> required = (await RequiredAsync([student.Id], ct)).GetValueOrDefault(student.Id, []);
        IReadOnlyDictionary<Guid, IReadOnlyList<CatalogName>> held = await SpecializationsAsync([.. found.Select(u => u.Id)], ct);
        return
        [
            .. found.Select(u => new CareTeamCandidate(new DiagnosisActor(u.Id, u.FullName, u.FullNameEn), held[u.Id], Matches(required, held[u.Id])))
                .OrderByDescending(c => c.Matches).ThenBy(c => PersonSort.Key(sort, c.User.FullName, c.User.FullNameEn), StringComparer.Ordinal).ThenBy(c => c.User.Id)
                .Take(ListCareTeamCandidatesQuery.Max),
        ];

        static bool Has(string? value, string sought) => value?.Contains(sought, StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>Who is on the student's care team, whether or not they still work in the branch.</summary>
    public async Task<IReadOnlyList<Guid>> MemberIdsAsync(Guid studentId, CancellationToken ct) =>
        await db.CareTeamMembers.AsNoTracking().Where(m => m.StudentId == studentId && m.RemovedAt == null).Select(m => m.UserId).ToListAsync(ct);

    /// <summary>What each student requires, by code; absent when nothing is.</summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CatalogName>>> RequiredAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        var counting = (await basis.GetAsync(studentIds, ct))
            .Select(b => (Student: b.Key, Ids: b.Value.CategoryId is { } category ? [.. b.Value.DiagnosisIds, category] : b.Value.DiagnosisIds))
            .Where(b => b.Ids.Count > 0).ToList();
        IReadOnlyDictionary<Guid, IReadOnlyList<EntryName>> byEntry = await catalog.GetManyAsync([.. counting.SelectMany(c => c.Ids).Distinct()], ct);
        return counting.ToDictionary(c => c.Student, c => (IReadOnlyList<CatalogName>)
        [
            .. c.Ids.SelectMany(id => byEntry.GetValueOrDefault(id, [])).DistinctBy(e => e.Id).OrderBy(e => e.Code, StringComparer.Ordinal)
                .Select(e => new CatalogName(e.Id, e.Code, e.NameAr, e.NameEn)),
        ]);
    }

    /// <summary>What each of the users holds, by code; an empty list for one who holds none.</summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CatalogName>>> SpecializationsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        IReadOnlyList<TeacherSpecializationSummary> held = await teachers.GetSpecializationsAsync(userIds, ct);
        var names = (await definitions.GetManyAsync(held.SelectMany(h => h.SpecializationIds), ct))
            .ToDictionary(d => d.Id, d => new CatalogName(d.Id, d.Code, d.NameAr, d.NameEn));
        return held.ToDictionary(h => h.UserId, h => (IReadOnlyList<CatalogName>)
            [.. h.SpecializationIds.Where(names.ContainsKey).Select(id => names[id]).OrderBy(n => n.Code, StringComparer.Ordinal)]);
    }

    public static bool Matches(IReadOnlyList<CatalogName> required, IReadOnlyList<CatalogName> held) =>
        required.Any(r => held.Any(h => h.Id == r.Id));
}
