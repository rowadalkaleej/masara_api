using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using BuildingBlocks.Validation;
using Diagnosis.Contracts.SupervisorWork;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Application.Features.Ieps;
using Iep.Application.Features.Reports;
using Iep.Application.Features.Schedules;
using Iep.Contracts.Ieps;
using Iep.Contracts.Reports;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Attention;

/// <summary>A branch whose overview the caller may open.</summary>
/// <param name="CanDecide">As a Supervisor there or the Head Supervisor. The others only read.</param>
internal sealed record OverviewedBranch(BranchSummary Branch, bool CanDecide);

/// <summary>The one place for who opens the branch overview, by the staff roles as in <see cref="IepAccess"/>: who reads or changes every IEP of a branch, and not
/// a care team member, who has only their own students.</summary>
internal sealed class OverviewAccess(IUserDirectory users, IBranchDirectory directory, IScopeContext scope, ICurrentUser user)
{
    /// <summary>Without a deactivated one. 403 for whoever has none of the roles.</summary>
    /// <param name="only">Null for all of them.</param>
    public async Task<Result<IReadOnlyList<OverviewedBranch>>> BranchesAsync(Guid? only, CancellationToken ct)
    {
        Guid me = user.UserId ?? Guid.Empty;
        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(me, ct);
        bool readsAll = (await users.GetOrganizationAdministratorsAsync(ct)).Contains(me);
        HashSet<Guid> reads = [.. await users.GetBranchesManagedByAsync(me, ct), .. await users.GetBranchesCoordinatedByAsync(me, ct)];
        if (held is { IsHeadSupervisor: false, SupervisorBranchIds.Count: 0 } && !readsAll && reads.Count == 0)
        {
            return IepErrors.OverviewNotForRole;
        }

        List<OverviewedBranch> found = [];
        foreach (BranchSummary branch in (await directory.GetAllAsync(ct)).Where(b => b.IsActive && (only is null || b.Id == only)))
        {
            bool decides = (held.IsHeadSupervisor || held.SupervisorBranchIds.Contains(branch.Id)) && await scope.CanAccessBranchAsync(branch.Id, null, ct);
            if (decides || readsAll || reads.Contains(branch.Id) && await scope.CanAccessBranchAsync(branch.Id, StudentsPermissions.StudentsView, ct))
            {
                found.Add(new OverviewedBranch(branch, decides));
            }
        }

        return Result.Success<IReadOnlyList<OverviewedBranch>>(found);
    }

    /// <summary>404 for one out of reach.</summary>
    public async Task<Result<OverviewedBranch>> ToBranchAsync(Guid branchId, CancellationToken ct)
    {
        Result<IReadOnlyList<OverviewedBranch>> found = await BranchesAsync(branchId, ct);
        return found.IsFailure ? found.Error : found.Value!.Count == 0 ? ScopeErrors.NotFound : found.Value[0];
    }
}

/// <summary>Special education students with what waits about them.</summary>
/// <param name="All">Each once.</param>
internal sealed record OverviewedStudents(IReadOnlyList<StudentSummary> All, AttentionList Attention)
{
    /// <summary>Those for whom nothing waits, by name (<see cref="PersonSort"/>).</summary>
    public IReadOnlyList<StudentSummary> NothingWaits(string? sort)
    {
        var waiting = Attention.WaitsForDecision.Concat(Attention.WorthALook).Select(i => i.Student.Id).ToHashSet();
        return
        [
            .. All.Where(s => !waiting.Contains(s.Id)).OrderBy(s => PersonSort.Key(sort, s.FullNameAr, s.FullNameEn), StringComparer.Ordinal).ThenBy(s => s.Id),
        ];
    }

    public OverviewedStudents In(Guid branchId) => new(
        [.. All.Where(s => s.BranchId == branchId)],
        new AttentionList([.. Attention.WaitsForDecision.Where(i => i.BranchId == branchId)], [.. Attention.WorthALook.Where(i => i.BranchId == branchId)]));
}

/// <summary>Who is a special education student (glossary), as things are now. What waits is what the attention list says, so the two never disagree.</summary>
internal sealed class OverviewReads(IepDbContext db, AttentionReads attention, ISpecialEducationStudents diagnosis, IStudentDirectory students)
{
    public async Task<OverviewedStudents> InBranchesAsync(IReadOnlyCollection<Guid> branchIds, CancellationToken ct) =>
        await AmongAsync(await students.GetApplicantsAndEnrolledAsync(branchIds, ct), ct);

    /// <summary>Those of the students who are one. However many there are, the number of queries is the same.</summary>
    /// <param name="about">Applicants and enrolled students.</param>
    public async Task<OverviewedStudents> AmongAsync(IReadOnlyList<StudentSummary> about, CancellationToken ct)
    {
        Guid[] ids = [.. about.Select(s => s.Id)];
        AttentionList waiting = await attention.OfStudentsAsync(about, ct);
        HashSet<Guid> special =
        [
            .. await diagnosis.WhichAreAsync(ids, ct),
            .. await db.Ieps.Where(i => ids.Contains(i.StudentId)).Select(i => i.StudentId).Distinct().ToListAsync(ct),
            .. waiting.WaitsForDecision.Concat(waiting.WorthALook).Select(i => i.Student.Id),
        ];
        return new OverviewedStudents([.. about.Where(s => special.Contains(s.Id))], waiting);
    }
}

/// <summary>The next week of a branch, while its Supervisors still have to plan it.</summary>
internal sealed class NextWeekReads(BranchWeekReads weeks, PlannedWeekReads planned, BranchDateReads dates)
{
    /// <summary>The first school day of the next week that has not begun: in the break before a week that is this one. Null when its Class Schedule is approved, when it
    /// has no day with school, and when nothing is planned or left to plan in it.</summary>
    /// <param name="atSchool">The students of the branch who did not leave. The IEP of one who did stays Active until somebody ends it.</param>
    public async Task<DateOnly?> ToApproveAsync(Guid branchId, IReadOnlySet<Guid> atSchool, CancellationToken ct)
    {
        DateOnly today = await dates.TodayInAsync(branchId, ct);
        BranchWeek next = await weeks.OfAsync(branchId, today, ct);
        if (next.First <= today)
        {
            next = await weeks.OfAsync(branchId, next.Last.AddDays(1), ct);
        }

        if (!next.Days.Any(d => d.IsSchoolDay && !d.IsDayOff) || await planned.ScheduleOfAsync(next, ct) is { IsApproved: true })
        {
            return null;
        }

        PlannedWeek week = await planned.OfAsync(branchId, next.First, ct);
        bool hasSessions = week.Sessions.Any(s => s.Session.IsPlanned && s.Iep.Status == IepStatus.Active && atSchool.Contains(s.Iep.StudentId))
            || week.Services.Values.Any(s => atSchool.Contains(s.Iep.StudentId) && week.LeftOf(s) > 0);
        return hasSessions ? next.First : null;
    }
}

internal sealed class GetBranchOverviewValidator : AbstractValidator<GetBranchOverviewQuery>
{
    public GetBranchOverviewValidator()
    {
        RuleFor(q => q.BranchId).NotNull();
        RuleFor(q => q.Kind).Must(k => k is null || Enum.GetNames<OverviewKind>().Contains(k)).WithErrorCode(ValidationErrorCodes.Invalid)
            .WithMessage("This is no kind of the overview.");
    }
}

internal sealed class GetBranchOverviewHandler(OverviewAccess access, OverviewReads overview, NextWeekReads nextWeek, BranchDateReads dates)
    : IQueryHandler<GetBranchOverviewQuery, BranchOverview>
{
    public async Task<Result<BranchOverview>> HandleAsync(GetBranchOverviewQuery query, CancellationToken ct = default)
    {
        Result<OverviewedBranch> found = await access.ToBranchAsync(query.BranchId!.Value, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (BranchSummary branch, bool canDecide) = found.Value!;
        OverviewedStudents students = await overview.InBranchesAsync([branch.Id], ct);
        (int decisions, int looks) = OverviewRows.CountsOf(students.Attention);
        OverviewKind? kind = query.Kind is { } name ? Enum.Parse<OverviewKind>(name) : null;
        (IReadOnlyList<OverviewRow> toDecide, IReadOnlyList<OverviewRow> toLookAt) =
            OverviewRows.Of(students.Attention, kind, await dates.TodayInAsync(branch.Id, ct), canDecide);
        return new BranchOverview(
            branch.Id, branch.NameAr, branch.NameEn, canDecide, decisions, looks, students.All.Count - decisions - looks,
            [.. OverviewRows.KindsOf(students.Attention)], toDecide, toLookAt,
            canDecide ? await nextWeek.ToApproveAsync(branch.Id, students.All.Select(s => s.Id).ToHashSet(), ct) : null);
    }
}

internal sealed class ListNothingWaitsValidator : AbstractValidator<ListNothingWaitsQuery>
{
    public ListNothingWaitsValidator() => RuleFor(q => q.BranchId).NotNull();
}

internal sealed class ListNothingWaitsHandler(OverviewAccess access, OverviewReads overview) : IQueryHandler<ListNothingWaitsQuery, PageResponse<IepStudent>>
{
    public async Task<Result<PageResponse<IepStudent>>> HandleAsync(ListNothingWaitsQuery query, CancellationToken ct = default)
    {
        Result<OverviewedBranch> branch = await access.ToBranchAsync(query.BranchId!.Value, ct);
        if (branch.IsFailure)
        {
            return branch.Error;
        }

        (int page, int size) = PageResponse<IepStudent>.Normalize(query.Page, query.PageSize);
        IReadOnlyList<StudentSummary> found = (await overview.InBranchesAsync([query.BranchId.Value], ct)).NothingWaits(query.Sort);
        return !PageWindow.TrySkip(page, size, out int skip) ? PageResponse<IepStudent>.Empty(page, size, found.Count)
            : new PageResponse<IepStudent>([.. found.Skip(skip).Take(size).Select(IepReads.StudentOf)], page, size, found.Count);
    }
}

internal sealed class ListOverviewBranchesHandler(OverviewAccess access, OverviewReads overview, BranchDateReads dates)
    : IQueryHandler<ListOverviewBranchesQuery, IReadOnlyList<OverviewBranchLine>>
{
    public async Task<Result<IReadOnlyList<OverviewBranchLine>>> HandleAsync(ListOverviewBranchesQuery query, CancellationToken ct = default)
    {
        Result<IReadOnlyList<OverviewedBranch>> found = await access.BranchesAsync(null, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        OverviewedStudents all = await overview.InBranchesAsync([.. found.Value!.Select(b => b.Branch.Id)], ct);
        List<OverviewBranchLine> lines = [];
        foreach ((BranchSummary branch, bool canDecide) in found.Value!)
        {
            OverviewedStudents there = all.In(branch.Id);
            IReadOnlyList<AttentionItem> decisions = there.Attention.WaitsForDecision;
            lines.Add(new OverviewBranchLine(
                branch.Id, branch.NameAr, branch.NameEn, canDecide, there.All.Count, OverviewRows.CountsOf(there.Attention).Decisions,
                decisions.Count == 0 ? null : OverviewRows.DaysSince(decisions[0].Since, await dates.TodayInAsync(branch.Id, ct)),
                decisions.Count(i => i.Kind == nameof(AttentionKind.OverdueConversation))));
        }

        return Result.Success<IReadOnlyList<OverviewBranchLine>>([.. lines.OrderByDescending(l => l.WaitingForDecision).ThenByDescending(l => l.LongestWaitDays)]);
    }
}

internal sealed class SearchOverviewValidator : AbstractValidator<SearchOverviewQuery>
{
    public SearchOverviewValidator() => RuleFor(q => q.Search).NotEmpty().MaximumLength(200);
}

internal sealed class SearchOverviewHandler(OverviewAccess access, OverviewReads overview, IStudentDirectory students)
    : IQueryHandler<SearchOverviewQuery, OverviewSearch>
{
    private const int Most = 20;

    public async Task<Result<OverviewSearch>> HandleAsync(SearchOverviewQuery query, CancellationToken ct = default)
    {
        Result<IReadOnlyList<OverviewedBranch>> found = await access.BranchesAsync(null, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var branches = found.Value!.ToDictionary(b => b.Branch.Id, b => b.Branch);
        string text = query.Search!.Trim();
        StudentSummary[] named =
        [
            .. (await students.GetApplicantsAndEnrolledAsync(branches.Keys, ct)).Where(s => Has(s.FullNameAr) || Has(s.FullNameEn) || Has(s.StudentNumber)),
        ];
        IReadOnlyList<StudentSummary> all = (await overview.AmongAsync(named, ct)).All;
        return new OverviewSearch(
            [
                .. all.OrderBy(s => PersonSort.Key(query.Sort, s.FullNameAr, s.FullNameEn), StringComparer.Ordinal).ThenBy(s => s.Id).Take(Most)
                    .Select(s => new OverviewFound(IepReads.StudentOf(s), s.BranchId, branches[s.BranchId].NameAr, branches[s.BranchId].NameEn)),
            ], all.Count > Most);

        bool Has(string? value) => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
    }
}

internal sealed class GetOverviewStudentHandler(
    IepDbContext db, OverviewAccess access, OverviewReads overview, IStudentDirectory students, ProgressReads progress, ReviewFlagReads flags,
    ReportChangeReads changes, BranchDateReads dates) : IQueryHandler<GetOverviewStudentQuery, OverviewStudent>
{
    public async Task<Result<OverviewStudent>> HandleAsync(GetOverviewStudentQuery query, CancellationToken ct = default)
    {
        Result<IReadOnlyList<OverviewedBranch>> branches = await access.BranchesAsync(null, ct);
        if (branches.IsFailure)
        {
            return branches.Error;
        }

        if ((await students.GetAsync([query.StudentId], ct)).SingleOrDefault() is not { IsApplicantOrEnrolled: true } student
            || branches.Value!.SingleOrDefault(b => b.Branch.Id == student.BranchId) is not { } branch
            || await overview.AmongAsync([student], ct) is not { All.Count: 1 } found)
        {
            return IepErrors.StudentNotFound;
        }

        BranchClock clock = await dates.ClockAsync(student, ct);
        return new OverviewStudent(
            IepReads.StudentOf(student), student.BranchId, branch.CanDecide, ReasonsOf(found.Attention.WaitsForDecision), ReasonsOf(found.Attention.WorthALook),
            await IepAsync(student.Id, clock, ct), await ReportAsync(student.Id, clock, ct));

        OverviewReason[] ReasonsOf(IEnumerable<AttentionItem> items) => [.. items.Select(i => OverviewRows.ReasonOf(i, clock.Today, branch.CanDecide))];
    }

    /// <summary>One that was cancelled as a Draft never had a start date.</summary>
    private async Task<OverviewIep?> IepAsync(Guid studentId, BranchClock clock, CancellationToken ct)
    {
        IndividualPlan? iep = await db.Ieps.AsNoTracking().Include(i => i.Objectives).Where(i => i.StudentId == studentId && i.StartDate != null)
            .OrderByDescending(i => i.Status == IepStatus.Active).ThenByDescending(i => i.EndedAt).ThenByDescending(i => i.Id).FirstOrDefaultAsync(ct);
        if (iep is null)
        {
            return null;
        }

        ProgressAverage average = ProgressReads.AverageOf(iep.Objectives, await progress.OfAsync(iep.Objectives, ct));
        IQueryable<Session> sessions = db.Sessions.OfIep(db, iep.Id).Where(s => s.NotHeldReason != NotHeldReason.IepEnded);
        return new OverviewIep(
            iep.Id, iep.Status.ToString(), iep.EndedHow?.ToString(), clock.DateOf(iep.EndedAt), ProgressReads.ItemOf(average),
            await sessions.CountAsync(s => s.Status == SessionStatus.Complete, ct), await sessions.CountAsync(ct),
            (await flags.OpenOfAsync(iep, ct)).Sum(f => f.Count()));
    }

    private async Task<OverviewReport> ReportAsync(Guid studentId, BranchClock clock, CancellationToken ct)
    {
        ProgressReport? newest = await db.ProgressReports.AsNoTracking()
            .Where(r => db.Ieps.Any(i => i.Id == r.IepId && i.StudentId == studentId) && (r.Status == ReportStatus.Draft || r.Status == ReportStatus.Published))
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        return newest is null ? new OverviewReport("None", null)
            : newest.Status == ReportStatus.Draft ? new OverviewReport("ToPublish", null)
            : new OverviewReport((await changes.OfAsync(newest.IepId, [newest], ct)).Count > 0 ? "DataChanged" : "Published", clock.DateOf(newest.PublishedAt));
    }
}

/// <summary>By the same rule as the list of all reports to publish: a Supervisor still publishes or discards one after the student left.</summary>
internal sealed class ListReportsOfWhoLeftHandler(IepDbContext db, IepAccess access)
    : IQueryHandler<ListReportsOfWhoLeftQuery, IReadOnlyList<ReportToPublish>>
{
    public async Task<Result<IReadOnlyList<ReportToPublish>>> HandleAsync(ListReportsOfWhoLeftQuery query, CancellationToken ct = default)
    {
        var drafts = await db.ProgressReports.AsNoTracking().Where(r => r.Status == ReportStatus.Draft)
            .Join(db.Ieps, r => r.IepId, i => i.Id, (r, i) => new { Report = r, i.StudentId })
            .OrderBy(r => r.Report.CreatedAt).ThenBy(r => r.Report.Id).ToListAsync(ct);
        var left = (await access.SupervisesAsync([.. drafts.Select(d => d.StudentId).Distinct()], ct)).Where(s => !s.IsApplicantOrEnrolled).ToDictionary(s => s.Id);
        return Result.Success<IReadOnlyList<ReportToPublish>>(
        [
            .. drafts.Where(d => left.ContainsKey(d.StudentId)).Select(d => new ReportToPublish(
                d.Report.Id, d.Report.IepId, IepReads.StudentOf(left[d.StudentId]), d.Report.Kind.ToString(), ProgressReportReads.TermOf(d.Report),
                d.Report.VersionNumber, d.Report.FirstDay, d.Report.LastDay, d.Report.CreatedAt)),
        ]);
    }
}
