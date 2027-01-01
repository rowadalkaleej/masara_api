using BuildingBlocks;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;
using Students.Application.Features.Enrolments;
using Students.Application.Features.Families;
using Students.Application.Features.Students;
using Students.Contracts.Enrolments;
using Students.Contracts.Families;
using Students.Contracts.MyChildren;
using Students.Contracts.Students;
using Students.Domain;
using Students.Domain.Enrolments;
using Students.Domain.Families;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.MyChildren;

/// <summary>
/// The signed-in parent's children (students plan, <c>IParentScope</c>): students they are a guardian of with access,
/// while the child is an applicant or active (R1). Not while the child is suspended.
/// </summary>
internal sealed class ParentAccess(StudentsDbContext db, ICurrentUser currentUser)
{
    public static readonly StudentStatus[] Current = [StudentStatus.Applicant, StudentStatus.Active];

    public Guid? UserId => currentUser.UserId;

    public IQueryable<StudentGuardian> MyLinks() => Links(db).Where(g => g.UserId == currentUser.UserId);

    /// <summary>The same rule for every guardian (<c>IStudentDirectory</c>).</summary>
    public static IQueryable<StudentGuardian> Links(StudentsDbContext db) =>
        LinksAlsoAfterLeaving(db).Where(g => db.Students.Any(s => s.Id == g.StudentId && Current.Contains(s.Status)));

    /// <summary>The guardians with access, also to a student who left the school, but not while a suspension stands.</summary>
    public static IQueryable<StudentGuardian> LinksAlsoAfterLeaving(StudentsDbContext db) =>
        db.Guardians.Where(g => g.HasAccess && !db.Suspensions.Any(x => x.StudentId == g.StudentId && x.EndedAt == null));

    /// <summary>Those that give nothing for now, whatever the status of the student is: a suspension stands.</summary>
    public static IQueryable<StudentGuardian> SuspendedLinks(StudentsDbContext db) =>
        db.Guardians.Where(g => g.HasAccess && db.Suspensions.Any(x => x.StudentId == g.StudentId && x.EndedAt == null));

    public async Task<Student?> FindAsync(Guid studentId, CancellationToken ct) =>
        await MyLinks().AnyAsync(g => g.StudentId == studentId, ct)
            ? await db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == studentId, ct)
            : null;
}

internal sealed class ListMyChildrenHandler(StudentsDbContext db, ParentAccess parent, FamilyReads family, EnrolmentReads enrolments, Education.Contracts.IEducationDirectory education)
    : IQueryHandler<ListMyChildrenQuery, IReadOnlyList<MyChildItem>>
{
    public async Task<Result<IReadOnlyList<MyChildItem>>> HandleAsync(ListMyChildrenQuery query, CancellationToken ct = default)
    {
        var rows = await parent.MyLinks().Join(db.Students.AsNoTracking(), g => g.StudentId, s => s.Id, (g, s) => new { g.Relation, Student = s })
            .OrderBy(x => x.Student.DateOfBirth).ToListAsync(ct);
        Guid[] ids = [.. rows.Select(r => r.Student.Id)];
        Dictionary<Guid, BranchSummary> branches = await family.BranchesAsync(rows.Select(r => r.Student.BranchId), ct);
        Dictionary<Guid, Enrolment> current = await enrolments.CurrentAsync(ids, ct);
        var grades = (await education.GetGradesAsync(current.Values.Select(e => e.GradeId), ct)).ToDictionary(g => g.Id);
        var groups = (await education.GetGroupsAsync(current.Values.Select(e => e.GroupId), ct)).ToDictionary(g => g.Id);
        return Result.Success<IReadOnlyList<MyChildItem>>([.. rows.Select(r =>
        {
            Enrolment? e = current.GetValueOrDefault(r.Student.Id);
            Education.Contracts.StructureSummary? grade = e is null ? null : grades.GetValueOrDefault(e.GradeId);
            Education.Contracts.GroupSummary? group = e is null ? null : groups.GetValueOrDefault(e.GroupId);
            BranchSummary? branch = branches.GetValueOrDefault(r.Student.BranchId);
            return new MyChildItem(r.Student.Id, r.Student.FullNameAr, r.Student.FullNameEn, r.Student.StudentNumber, r.Student.BranchId,
                branch?.NameAr, branch?.NameEn, grade?.NameAr, grade?.NameEn, group?.NameAr, group?.NameEn, r.Student.PhotoKey != null,
                r.Relation.ToString());
        })]);
    }
}

internal sealed class GetMyChildHandler(StudentsDbContext db, ParentAccess parent, StudentReads students, FamilyReads family, EnrolmentReads enrolments)
    : IQueryHandler<GetMyChildQuery, MyChildDetails>
{
    public async Task<Result<MyChildDetails>> HandleAsync(GetMyChildQuery query, CancellationToken ct = default)
    {
        if (await parent.FindAsync(query.StudentId, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        HashSet<Guid> mine = [.. await parent.MyLinks().Select(g => g.StudentId).ToListAsync(ct)];
        IReadOnlyList<SiblingItem> siblings = await family.SiblingsAsync(student, ct);
        List<Enrolment> rows = await db.Enrolments.AsNoTracking().Where(e => e.StudentId == student.Id).OrderByDescending(e => e.CreatedAt).ToListAsync(ct);
        StudentDetails details = await students.DetailsAsync(student, ct);
        FamilyDetails? record = student.FamilyId is { } familyId
            && await db.Families.AsNoTracking().SingleOrDefaultAsync(f => f.Id == familyId, ct) is { } f
                ? await family.FamilyAsync(f, ct) with { HasFamilyProblems = null, Members = [] }
                : null;
        return new MyChildDetails(
            details with { Social = new SocialResearchInput(), Noor = new NoorInput(), Notes = null },
            [.. (await family.GuardiansAsync(student.Id, ct)).Select(g => g.UserId == parent.UserId ? g : NameAndRelationOnly(g))],
            [.. siblings.Where(s => mine.Contains(s.StudentId)).Select(s => new MyChildSibling(s.StudentId, s.FullNameAr, s.FullNameEn, s.Relation))],
            await enrolments.ItemsAsync(rows, ct),
            record);
    }

    /// <summary>Review fix M2 (lotfi, 2026-12-10): a parent sees only the name and relation of the child's other
    /// guardians, never their ID number, contacts, address or link details.</summary>
    private static GuardianItem NameAndRelationOnly(GuardianItem g) => new(
        g.UserId, g.Relation, g.RelationOther, g.KinshipDegree, HasAccess: false, IsPrimary: false, IsLegalGuardian: false,
        IsEmergencyContact: false, LivesWithStudent: null, IsAlive: true, Priority: 0,
        new Identity.Contracts.Parents.ParentAccount(g.Parent.Id, g.Parent.FullName, g.Parent.FullNameEn, string.Empty, null, IsActive: true,
            HasParentRole: false, InvitationPending: false, null, null, null, new Identity.Contracts.Users.PersonFields(), 0));
}

internal sealed class GetMyChildPhotoHandler(ParentAccess parent, IFileStorage files) : IQueryHandler<GetMyChildPhotoQuery, Contracts.Students.StudentPhoto>
{
    public async Task<Result<Contracts.Students.StudentPhoto>> HandleAsync(GetMyChildPhotoQuery query, CancellationToken ct = default) =>
        await parent.FindAsync(query.StudentId, ct) is { PhotoKey: { } key } && await files.OpenReadAsync(key, ct) is { } file
            ? new Contracts.Students.StudentPhoto(file.Content, file.ContentType)
            : StudentsErrors.ImageNotFound;
}
