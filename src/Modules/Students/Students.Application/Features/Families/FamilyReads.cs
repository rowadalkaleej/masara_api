using BuildingBlocks.Scope;
using Education.Contracts;
using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using Students.Application.Features.Enrolments;
using Students.Application.Features.Students;
using Students.Contracts;
using Students.Contracts.Families;
using Students.Domain.Enrolments;
using Students.Domain.Families;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Families;

/// <summary>Reads shared by the guardian, family and relation handlers.</summary>
internal sealed class FamilyReads(StudentsDbContext db, IParentAccounts accounts, IBranchDirectory branches, IScopeContext scope, IEducationDirectory education, EnrolmentReads enrolments)
{
    public async Task<IReadOnlyList<GuardianItem>> GuardiansAsync(Guid studentId, CancellationToken ct)
    {
        List<StudentGuardian> links = await db.Guardians.AsNoTracking().Where(g => g.StudentId == studentId)
            .OrderByDescending(g => g.IsPrimary).ThenBy(g => g.Priority).ToListAsync(ct);
        var parents = (await accounts.GetManyAsync(links.Select(l => l.UserId), ct)).ToDictionary(p => p.Id);
        return [.. links.Where(l => parents.ContainsKey(l.UserId)).Select(l => l.ToItem(parents[l.UserId]))];
    }

    public async Task<FamilyDetails> FamilyAsync(Family family, CancellationToken ct)
    {
        List<Student> members = await db.Students.AsNoTracking().Where(s => s.FamilyId == family.Id).OrderBy(s => s.DateOfBirth).ToListAsync(ct);
        Dictionary<Guid, BranchSummary> branchOf = await BranchesAsync(members.Select(m => m.BranchId), ct);
        Dictionary<Guid, StructureSummary> grades = await CurrentGradesAsync(members.Select(m => m.Id), ct);
        List<FamilyMember> rows = [];
        foreach (Student m in members)
        {
            bool limited = !await scope.CanAccessBranchAsync(m.BranchId, StudentsPermissions.StudentsView, ct);
            StructureSummary? grade = grades.GetValueOrDefault(m.Id);
            BranchSummary? branch = branchOf.GetValueOrDefault(m.BranchId);
            rows.Add(new FamilyMember(m.Id, m.FullNameAr, m.FullNameEn, m.Gender.ToString(), m.BranchId, branch?.NameAr, branch?.NameEn, limited,
                grade?.NameAr, grade?.NameEn));
        }

        return new FamilyDetails(family.Id, family.FamilyCardNumber, family.HeadUserId, family.Address.ToFields(), family.MembersCount, family.SonsCount,
            family.DaughtersCount, family.HousingType, family.IncomeLevel, family.ParentsRelated, family.ParentsRelationText, family.HasFamilyProblems,
            rows, family.Version);
    }

    /// <summary>Brothers and sisters: the other students of the same family, then the added links (S4).</summary>
    public async Task<IReadOnlyList<SiblingItem>> SiblingsAsync(Student student, CancellationToken ct)
    {
        List<Student> sameFamily = student.FamilyId is { } familyId
            ? await db.Students.AsNoTracking().Where(s => s.FamilyId == familyId && s.Id != student.Id).ToListAsync(ct)
            : [];
        List<Guid> addedIds = await db.Relatives.AsNoTracking()
            .Where(r => r.StudentId == student.Id || r.RelativeStudentId == student.Id)
            .Select(r => r.StudentId == student.Id ? r.RelativeStudentId : r.StudentId)
            .ToListAsync(ct);
        HashSet<Guid> inFamily = [.. sameFamily.Select(s => s.Id)];
        Guid[] extra = [.. addedIds.Where(id => !inFamily.Contains(id))];
        List<Student> added = await db.Students.AsNoTracking().Where(s => extra.Contains(s.Id)).ToListAsync(ct);
        Dictionary<Guid, BranchSummary> branchOf = await BranchesAsync(sameFamily.Concat(added).Select(s => s.BranchId), ct);
        Dictionary<Guid, StructureSummary> grades = await CurrentGradesAsync(sameFamily.Concat(added).Select(s => s.Id), ct);

        List<SiblingItem> rows = [];
        foreach ((Student s, string source) in sameFamily.Select(s => (s, "SameFamily")).Concat(added.Select(s => (s, "Added"))).OrderBy(x => x.s.DateOfBirth))
        {
            bool limited = !await scope.CanAccessBranchAsync(s.BranchId, StudentsPermissions.StudentsView, ct);
            BranchSummary? branch = branchOf.GetValueOrDefault(s.BranchId);
            rows.Add(new SiblingItem(s.Id, s.FullNameAr, s.FullNameEn, s.Gender == StudentGender.Female ? "Sister" : "Brother", source,
                s.BranchId, branch?.NameAr, branch?.NameEn, limited ? null : s.StudentNumber, limited ? null : s.Status.ToString(), limited,
                grades.GetValueOrDefault(s.Id)?.NameAr, grades.GetValueOrDefault(s.Id)?.NameEn));
        }

        return rows;
    }

    /// <summary>The grade of each student's current enrolment (<see cref="EnrolmentReads.CurrentAsync"/>; shown even for other branches, S10).</summary>
    public async Task<Dictionary<Guid, StructureSummary>> CurrentGradesAsync(IEnumerable<Guid> studentIds, CancellationToken ct)
    {
        var gradeOf = (await enrolments.CurrentAsync([.. studentIds.Distinct()], ct)).ToDictionary(x => x.Key, x => x.Value.GradeId);
        var grades = (await education.GetGradesAsync(gradeOf.Values, ct)).ToDictionary(g => g.Id);
        return gradeOf.Where(x => grades.ContainsKey(x.Value)).ToDictionary(x => x.Key, x => grades[x.Value]);
    }

    public async Task<Dictionary<Guid, BranchSummary>> BranchesAsync(IEnumerable<Guid> branchIds, CancellationToken ct) =>
        (await branches.GetManyAsync(branchIds.Distinct(), ct)).ToDictionary(b => b.Id);

    /// <summary>Whether the caller holds <paramref name="permission"/> in the branch of one of the family's students.</summary>
    public async Task<bool> CanReachFamilyAsync(Guid familyId, string permission, CancellationToken ct)
    {
        foreach (Guid branch in await db.Students.Where(s => s.FamilyId == familyId).Select(s => s.BranchId).Distinct().ToListAsync(ct))
        {
            if (await scope.CanAccessBranchAsync(branch, permission, ct))
            {
                return true;
            }
        }

        return false;
    }
}

internal static class FamilyMapping
{
    public static GuardianItem ToItem(this StudentGuardian g, ParentAccount parent) =>
        new(g.UserId, g.Relation.ToString(), g.RelationOther, g.KinshipDegree, g.HasAccess, g.IsPrimary, g.IsLegalGuardian, g.IsEmergencyContact,
            g.LivesWithStudent, g.IsAlive, g.Priority, parent);
}
