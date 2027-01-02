using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Education.Contracts;
using Education.Contracts.Teaching;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Who teaches the group that a student is in, as Students and Education say now. Nothing is stored, so a move to another group or
/// a new teacher needs no step.</summary>
internal sealed class GroupTeacherReads(IStudentDirectory students, ITeacherDirectory teachers, IUserDirectory users)
{
    private static readonly string[] Teaching = [EducationPermissions.TeachingAssignable];

    /// <summary>By the id of the student. Only who still works as a teacher in the student's branch, and nobody for a student who left the
    /// school.</summary>
    public async Task<ILookup<Guid, Guid>> OfAsync(IReadOnlyCollection<StudentSummary> of, CancellationToken ct)
    {
        var branches = of.Where(s => s.IsApplicantOrEnrolled).ToDictionary(s => s.Id, s => s.BranchId);
        var groups = (await students.GetGroupsAsync(branches.Keys, ct)).Select(g => (g.StudentId, Group: new TaughtGroup(g.GroupId, g.GradeId))).ToList();
        ILookup<TaughtGroup, Guid> teaching = (await teachers.GetTeachersOfGroupsAsync([.. groups.Select(g => g.Group).Distinct()], ct))
            .ToLookup(t => t.Group, t => t.UserId);
        List<(Guid StudentId, Guid UserId)> found = [];
        foreach (IGrouping<Guid, (Guid StudentId, Guid UserId)> branch in groups
            .SelectMany(g => teaching[g.Group], (g, user) => (g.StudentId, UserId: user)).Distinct().GroupBy(t => branches[t.StudentId]))
        {
            IReadOnlySet<Guid> working = await users.FilterBranchHoldersAsync(branch.Key, Teaching, branch.Select(t => t.UserId).Distinct(), ct);
            found.AddRange(branch.Where(t => working.Contains(t.UserId)));
        }

        return found.ToLookup(t => t.StudentId, t => t.UserId);
    }
}

/// <summary>The accommodations of Active IEPs as the teachers of the students' groups see them. Whoever asks has checked that the caller is
/// one of them (<see cref="IepAccess.TeachesAsync"/>).</summary>
internal sealed class ClassAccommodationReads(IepDbContext db, ICurrentUser user)
{
    /// <summary>One for each student, in the order of the students.</summary>
    public async Task<IReadOnlyList<ClassAccommodations>> OfAsync(IReadOnlyList<StudentSummary> students, CancellationToken ct)
    {
        Guid me = user.UserId ?? Guid.Empty;
        Guid[] ids = [.. students.Select(s => s.Id)];
        Dictionary<Guid, Guid> ieps = await db.Ieps.Where(i => ids.Contains(i.StudentId) && i.Status == IepStatus.Active)
            .ToDictionaryAsync(i => i.StudentId, i => i.Id, ct);
        Guid[] iepIds = [.. ieps.Values];
        ILookup<Guid, IepAccommodation> accommodations = (await db.Accommodations.AsNoTracking().Include(a => a.Subjects)
            .Where(a => iepIds.Contains(a.IepId) && a.AddedAt != null).ToListAsync(ct)).ToLookup(a => a.IepId);
        Dictionary<Guid, DateTimeOffset> seen = await db.AccommodationLooks.AsNoTracking().Where(l => l.TeacherId == me && iepIds.Contains(l.IepId))
            .ToDictionaryAsync(l => l.IepId, l => l.SeenUpTo, ct);
        return
        [
            .. students.Select(s =>
            {
                Guid iep = ieps.GetValueOrDefault(s.Id);
                DateTimeOffset? upTo = seen.TryGetValue(iep, out DateTimeOffset at) ? at : null;
                return new ClassAccommodations(
                    new ClassStudent(s.Id, s.FullNameAr, s.FullNameEn),
                    [
                        .. IepSupportReads.InOrder(accommodations[iep]).Select(a => new ClassAccommodation(
                            IepReads.Entry(a.Entry), a.Type.ToString(), a.Subjects.Count == 0, IepSupportReads.SubjectsOf(a), a.Note,
                            AccommodationLook.MarkOf(a, upTo))),
                    ],
                    accommodations[iep].Max(a => a.LastNewsAt));
            }),
        ];
    }
}

internal sealed class GetClassAccommodationsHandler(IepAccess access, ClassAccommodationReads accommodations)
    : IQueryHandler<GetClassAccommodationsQuery, ClassAccommodations>
{
    public async Task<Result<ClassAccommodations>> HandleAsync(GetClassAccommodationsQuery query, CancellationToken ct = default) =>
        await access.TeachesAsync([query.StudentId], ct) is { Count: 1 } taught
            ? (await accommodations.OfAsync(taught, ct))[0]
            : IepErrors.StudentNotFound;
}

internal sealed class ListMyClassAccommodationsHandler(
    IepDbContext db, IepAccess access, ITeacherDirectory teachers, CareTeamReads careTeams, ClassAccommodationReads accommodations, ICurrentUser user)
    : IQueryHandler<ListMyClassAccommodationsQuery, IReadOnlyList<ClassAccommodations>>
{
    public async Task<Result<IReadOnlyList<ClassAccommodations>>> HandleAsync(ListMyClassAccommodationsQuery query, CancellationToken ct = default)
    {
        // Everybody's home page may ask, and most people teach nothing.
        Guid me = user.UserId ?? Guid.Empty;
        if ((await teachers.GetAssignmentsAsync(me, null, ct)).Count == 0)
        {
            return Result.Success<IReadOnlyList<ClassAccommodations>>([]);
        }

        Guid[] students = await db.Ieps
            .Where(i => i.Status == IepStatus.Active && db.Accommodations.Any(a => a.IepId == i.Id && a.AddedAt != null))
            .Select(i => i.StudentId).ToArrayAsync(ct);
        IReadOnlyList<StudentSummary> taught = await access.TeachesAsync(students, ct);
        ILookup<Guid, Guid> onCareTeam = await careTeams.WithAccessAsync(taught, ct);
        return Result.Success<IReadOnlyList<ClassAccommodations>>(
        [
            .. (await accommodations.OfAsync([.. taught.Where(s => !onCareTeam[s.Id].Contains(me))], ct))
                .OrderBy(s => s.Accommodations.All(a => a.Mark is null)).ThenBy(s => s.Student.FullNameAr, PersonSort.Names).ThenBy(s => s.Student.Id),
        ]);
    }
}

internal sealed class MarkClassAccommodationsSeenValidator : AbstractValidator<MarkClassAccommodationsSeenCommand>
{
    public MarkClassAccommodationsSeenValidator()
    {
        RuleFor(c => c.Seen).NotNull();
        RuleForEach(c => c.Seen).NotNull().ChildRules(seen =>
        {
            seen.RuleFor(s => s.StudentId).NotNull();
            seen.RuleFor(s => s.LastNewsAt).NotNull();
        });
    }
}

internal sealed class MarkClassAccommodationsSeenHandler(IepDbContext db, IepAccess access, ICurrentUser user)
    : ICommandHandler<MarkClassAccommodationsSeenCommand>
{
    public async Task<Result> HandleAsync(MarkClassAccommodationsSeenCommand command, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        var seen = command.Seen!.GroupBy(s => s.StudentId!.Value).ToDictionary(s => s.Key, s => s.Max(x => x.LastNewsAt!.Value));
        Guid[] taught = [.. (await access.TeachesAsync(seen.Keys, ct)).Select(s => s.Id)];
        var ieps = await db.Ieps.Where(i => taught.Contains(i.StudentId) && i.Status == IepStatus.Active).Select(i => new
        {
            i.Id,
            i.StudentId,
            LastNewsAt = db.Accommodations.Where(a => a.IepId == i.Id && a.AddedAt != null).Max(a => a.ChangedAt ?? a.AddedAt),
        }).ToListAsync(ct);
        foreach (var iep in ieps.Where(i => i.LastNewsAt is not null).OrderBy(i => i.Id))
        {
            // Never later than what there is to see, and never back: a page that was open for long can answer last.
            DateTimeOffset asked = seen[iep.StudentId].ToUniversalTime();
            DateTimeOffset upTo = asked < iep.LastNewsAt!.Value ? asked : iep.LastNewsAt.Value;
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO iep.accommodation_looks ("IepId", "TeacherId", "SeenUpTo") VALUES ({iep.Id}, {me}, {upTo})
                ON CONFLICT ("IepId", "TeacherId") DO UPDATE SET "SeenUpTo" = GREATEST(accommodation_looks."SeenUpTo", EXCLUDED."SeenUpTo")
                """, ct);
        }

        return Result.Success();
    }
}
