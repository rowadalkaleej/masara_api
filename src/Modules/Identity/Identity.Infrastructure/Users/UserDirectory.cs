using System.Linq.Expressions;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using Identity.Contracts.Users;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Users;

internal sealed class UserDirectory(IdentityModuleDbContext db) : IUserDirectory
{
    public Task<UserSummary?> GetAsync(Guid userId, CancellationToken ct = default) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new UserSummary(u.Id, u.FullName, u.Email!, u.IsActive, u.FullNameEn, u.EmployeeCode))
            .SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<UserSummary>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        return ids.Length == 0 ? [] : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new UserSummary(u.Id, u.FullName, u.Email!, u.IsActive, u.FullNameEn, u.EmployeeCode))
            .ToListAsync(ct);
    }

    public Task<UserSummary?> FindByEmailAsync(string email, CancellationToken ct = default)
    {
        string normalized = Domain.Users.ApplicationUser.NormalizeEmail(email);
        return db.Users.AsNoTracking().Where(u => u.NormalizedEmail == normalized)
            .Select(u => new UserSummary(u.Id, u.FullName, u.Email!, u.IsActive, u.FullNameEn, u.EmployeeCode))
            .SingleOrDefaultAsync(ct);
    }

    public Task<PageResponse<UserSummary>> SearchBranchHoldersAsync(
        Guid branchId, IReadOnlyCollection<string> permissions, string? search, int page, int pageSize, string? sort = null, CancellationToken ct = default) =>
        SearchAsync(BranchHolders(branchId, permissions), search, page, pageSize, sort, ct);

    public Task<PageResponse<UserSummary>> SearchStaffOfBranchAsync(
        Guid branchId, string? search, int page, int pageSize, string? sort = null, CancellationToken ct = default) =>
        SearchAsync(BranchStaff(branchId), search, page, pageSize, sort, ct);

    private static async Task<PageResponse<UserSummary>> SearchAsync(
        IQueryable<Domain.Users.ApplicationUser> users, string? search, int page, int pageSize, string? sort, CancellationToken ct)
    {
        (int p, int size) = PageResponse<UserSummary>.Normalize(page, pageSize);
        if (Like.Contains(search) is { } pattern)
        {
            users = users.Where(u => EF.Functions.ILike(u.FullName, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(u.FullNameEn!, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(u.EmployeeCode!, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(u.Email!, pattern, Like.EscapeCharacter));
        }

        int total = await users.CountAsync(ct);
        if (!PageWindow.TrySkip(p, size, out int skip))
        {
            return new PageResponse<UserSummary>([], p, size, total);
        }

        List<UserSummary> rows = await users.OrderBy(ByName(sort)).ThenBy(u => u.Id).Skip(skip).Take(size)
            .Select(u => new UserSummary(u.Id, u.FullName, u.Email!, u.IsActive, u.FullNameEn, u.EmployeeCode))
            .ToListAsync(ct);
        return new PageResponse<UserSummary>(rows, p, size, total);
    }

    public async Task<IReadOnlySet<Guid>> FilterBranchHoldersAsync(
        Guid branchId, IReadOnlyCollection<string> permissions, IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        return ids.Length == 0 ? new HashSet<Guid>()
            : (await BranchHolders(branchId, permissions).Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> FilterStaffOfBranchAsync(Guid branchId, IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        return ids.Length == 0 ? new HashSet<Guid>()
            : (await BranchStaff(branchId).Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> GetBranchesHoldingAsync(Guid userId, string permission, CancellationToken ct = default) =>
        (await db.Assignments.AsNoTracking()
            .Where(a => a.UserId == userId && a.ScopeType == ScopeType.Branch && a.ScopeId != null)
            .Where(a => db.Users.Any(u => u.Id == userId && u.IsActive))
            .Where(a => db.Roles.Any(r => r.Id == a.RoleId && r.IsActive && r.Permissions.Any(rp => rp.PermissionCode == permission)))
            .Select(a => a.ScopeId!.Value).Distinct().ToListAsync(ct)).ToHashSet();

    private IQueryable<Domain.Users.ApplicationUser> BranchHolders(Guid branchId, IReadOnlyCollection<string> permissions)
    {
        string[] codes = [.. permissions];
        return db.Users.AsNoTracking().Where(u => u.IsActive && db.Assignments.Any(a =>
            a.UserId == u.Id && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId
            && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive && r.Permissions.Any(rp => codes.Contains(rp.PermissionCode)))));
    }

    private static Expression<Func<Domain.Users.ApplicationUser, string>> ByName(string? sort) =>
        PersonSort.Column<Domain.Users.ApplicationUser>(sort, u => u.FullName, u => u.FullNameEn);

    private IQueryable<Domain.Users.ApplicationUser> BranchStaff(Guid branchId) =>
        db.Users.AsNoTracking().Where(u => u.IsActive && db.Assignments.Any(a =>
            a.UserId == u.Id && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive)));

    public async Task<PageResponse<BranchUser>> SearchUsersInBranchAsync(
        Guid branchId, string? search, int page, int pageSize, string? sort = null, CancellationToken ct = default)
    {
        (int p, int size) = PageResponse<BranchUser>.Normalize(page, pageSize);
        IQueryable<Domain.Users.ApplicationUser> users = db.Users.AsNoTracking()
            .Where(u => db.Assignments.Any(a => a.UserId == u.Id && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId));
        if (Like.Contains(search) is { } pattern)
        {
            users = users.Where(u => EF.Functions.ILike(u.FullName, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(u.FullNameEn!, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(u.Email!, pattern, Like.EscapeCharacter));
        }

        int total = await users.CountAsync(ct);
        if (!PageWindow.TrySkip(p, size, out int skip))
        {
            return new PageResponse<BranchUser>([], p, size, total);
        }

        // Every order ends on the id, so paging never repeats or skips a row.
        users = (sort ?? "name").Trim().ToLowerInvariant() switch
        {
            "-name" => users.OrderByDescending(u => u.FullName).ThenBy(u => u.Id),
            "nameen" => users.OrderBy(ByName(PersonSort.NameEn)).ThenBy(u => u.Id),
            "-nameen" => users.OrderByDescending(ByName(PersonSort.NameEn)).ThenBy(u => u.Id),
            _ => users.OrderBy(u => u.FullName).ThenBy(u => u.Id),
        };
        var rows = await users.Skip(skip).Take(size)
            .Select(u => new { u.Id, u.FullName, u.FullNameEn, Email = u.Email!, u.IsActive })
            .ToListAsync(ct);
        Guid[] ids = [.. rows.Select(r => r.Id)];
        var roles = await (
            from a in db.Assignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where ids.Contains(a.UserId) && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId
            orderby r.NameEn
            select new { a.UserId, Role = new UserRoleName(r.Id, r.NameAr, r.NameEn) })
            .ToListAsync(ct);
        ILookup<Guid, UserRoleName> byUser = roles.ToLookup(x => x.UserId, x => x.Role);

        return new PageResponse<BranchUser>(
            [.. rows.Select(r => new BranchUser(r.Id, r.FullName, r.FullNameEn, r.Email, r.IsActive, [.. byUser[r.Id]]))], p, size, total);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountUsersByBranchAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default)
    {
        Guid?[] ids = [.. branchIds.Distinct().Select(id => (Guid?)id)];
        return ids.Length == 0 ? new Dictionary<Guid, int>() : await db.Assignments.AsNoTracking()
            .Where(a => a.ScopeType == ScopeType.Branch && ids.Contains(a.ScopeId))
            .Where(a => db.Users.Any(u => u.Id == a.UserId && u.IsActive) && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive))
            .GroupBy(a => a.ScopeId!.Value)
            .Select(g => new { BranchId = g.Key, Users = g.Select(a => a.UserId).Distinct().Count() })
            .ToDictionaryAsync(x => x.BranchId, x => x.Users, ct);
    }

    public async Task<int> CountUsersInBranchesAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default)
    {
        Guid?[] ids = [.. branchIds.Distinct().Select(id => (Guid?)id)];
        return ids.Length == 0 ? 0 : await db.Assignments.AsNoTracking()
            .Where(a => a.ScopeType == ScopeType.Branch && ids.Contains(a.ScopeId))
            .Where(a => db.Users.Any(u => u.Id == a.UserId && u.IsActive) && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive))
            .Select(a => a.UserId).Distinct().CountAsync(ct);
    }

    public Task<Guid?> GetSystemRoleIdAsync(string systemKey, CancellationToken ct = default) =>
        db.Roles.AsNoTracking().Where(r => r.SystemKey == systemKey).Select(r => (Guid?)r.Id).SingleOrDefaultAsync(ct);

    public Task<bool> RoleCarriesAsync(Guid roleId, string permission, CancellationToken ct = default) =>
        db.Roles.AsNoTracking().AnyAsync(r => r.Id == roleId && r.IsActive && r.Permissions.Any(p => p.PermissionCode == permission), ct);

    public Task<bool> HoldsBranchManagerRoleAsync(Guid userId, Guid branchId, CancellationToken ct = default) =>
        db.Assignments.AsNoTracking().AnyAsync(a => a.UserId == userId && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId
            && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive && r.SystemKey == SystemRoleKeys.BranchManager), ct);

    public async Task<SpecialEducationScope> GetSpecialEducationScopeAsync(Guid userId, CancellationToken ct = default)
    {
        var held = await (
            from a in db.Assignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where a.UserId == userId && r.IsActive && db.Users.Any(u => u.Id == userId && u.IsActive)
                && (r.SystemKey == SystemRoleKeys.HeadSpecialEducationSupervisor || r.SystemKey == SystemRoleKeys.SpecialEducationSupervisor)
            select new { r.SystemKey, a.ScopeId })
            .ToListAsync(ct);

        return new SpecialEducationScope(
            held.Any(h => h.SystemKey == SystemRoleKeys.HeadSpecialEducationSupervisor),
            held.Where(h => h.SystemKey == SystemRoleKeys.SpecialEducationSupervisor && h.ScopeId is not null)
                .Select(h => h.ScopeId!.Value).ToHashSet());
    }

    public Task<IReadOnlyList<Guid>> GetSupervisorsOfBranchAsync(Guid branchId, CancellationToken ct = default) =>
        GetHoldersInBranchAsync(branchId, [SystemRoleKeys.SpecialEducationSupervisor], ct);

    public Task<IReadOnlySet<Guid>> GetBranchesWithSupervisorAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default) =>
        GetBranchesWithAsync(branchIds, SystemRoleKeys.SpecialEducationSupervisor, ct);

    public Task<IReadOnlySet<Guid>> GetBranchesWithManagerAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default) =>
        GetBranchesWithAsync(branchIds, SystemRoleKeys.BranchManager, ct);

    private async Task<IReadOnlySet<Guid>> GetBranchesWithAsync(IEnumerable<Guid> branchIds, string systemRoleKey, CancellationToken ct)
    {
        Guid?[] ids = [.. branchIds.Distinct().Select(id => (Guid?)id)];
        return ids.Length == 0 ? new HashSet<Guid>() : (await HeldInBranches([systemRoleKey]).Where(a => ids.Contains(a.ScopeId))
            .Select(a => a.ScopeId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> GetBranchesWithWaitingAppointmentAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. branchIds.Distinct()];
        return (await db.SupervisorAppointments.AsNoTracking().Where(a => ids.Contains(a.BranchId))
            .Select(a => a.BranchId).Distinct().ToListAsync(ct)).ToHashSet();
    }

    public Task<IReadOnlyList<Guid>> GetManagersAndCoordinatorsOfBranchAsync(Guid branchId, CancellationToken ct = default) =>
        GetHoldersInBranchAsync(branchId, [SystemRoleKeys.BranchManager, SystemRoleKeys.AcademicCoordinator], ct);

    public Task<IReadOnlyList<Guid>> GetManagersOfBranchAsync(Guid branchId, CancellationToken ct = default) =>
        GetHoldersInBranchAsync(branchId, [SystemRoleKeys.BranchManager], ct);

    public async Task<IReadOnlyList<Guid>> GetWaitingAppointmentsAsync(CancellationToken ct = default) =>
        await db.SupervisorAppointments.AsNoTracking().Select(a => a.Id).ToListAsync(ct);

    private async Task<IReadOnlyList<Guid>> GetHoldersInBranchAsync(Guid branchId, string[] systemRoleKeys, CancellationToken ct) =>
        await HeldInBranches(systemRoleKeys).Where(a => a.ScopeId == branchId).Select(a => a.UserId).Distinct().ToListAsync(ct);

    /// <summary>Who counts as holding one of the roles in a branch: an active user, by an active role.</summary>
    private IQueryable<UserRoleAssignment> HeldInBranches(string[] systemRoleKeys) =>
        db.Assignments.AsNoTracking().Where(a => a.ScopeType == ScopeType.Branch && a.ScopeId != null
            && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive && r.SystemKey != null && systemRoleKeys.Contains(r.SystemKey))
            && db.Users.Any(u => u.Id == a.UserId && u.IsActive));

    public Task<IReadOnlySet<Guid>> GetBranchesManagedByAsync(Guid userId, CancellationToken ct = default) =>
        GetBranchesOfRoleAsync(userId, SystemRoleKeys.BranchManager, ct);

    public Task<IReadOnlySet<Guid>> GetBranchesCoordinatedByAsync(Guid userId, CancellationToken ct = default) =>
        GetBranchesOfRoleAsync(userId, SystemRoleKeys.AcademicCoordinator, ct);

    private async Task<IReadOnlySet<Guid>> GetBranchesOfRoleAsync(Guid userId, string systemRoleKey, CancellationToken ct) =>
        (await HeldInBranches([systemRoleKey]).Where(a => a.UserId == userId).Select(a => a.ScopeId!.Value).ToListAsync(ct)).ToHashSet();

    public async Task<IReadOnlyList<TeacherOrSpecialist>> GetTeachersAndSpecialistsAsync(
        IEnumerable<Guid> branchIds, IEnumerable<Guid>? userIds = null, CancellationToken ct = default)
    {
        Guid?[] branches = [.. branchIds.Distinct().Select(id => (Guid?)id)];
        IQueryable<UserRoleAssignment> assignments = db.Assignments.AsNoTracking()
            .Where(a => a.ScopeType == ScopeType.Branch && branches.Contains(a.ScopeId) && db.Users.Any(u => u.Id == a.UserId && u.IsActive));
        if (userIds is not null)
        {
            Guid[] among = [.. userIds.Distinct()];
            assignments = assignments.Where(a => among.Contains(a.UserId));
        }

        var held = await (
            from a in assignments
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where r.IsActive && (r.SystemKey == SystemRoleKeys.Teacher || r.SystemKey == SystemRoleKeys.Specialist)
            select new { BranchId = a.ScopeId!.Value, a.UserId, r.SystemKey })
            .ToListAsync(ct);
        return [.. held.GroupBy(h => (h.BranchId, h.UserId))
            .Select(g => new TeacherOrSpecialist(g.Key.BranchId, g.Key.UserId, g.Any(h => h.SystemKey == SystemRoleKeys.Specialist)))];
    }

    public Task<IReadOnlyList<Guid>> GetHeadSupervisorsAsync(CancellationToken ct = default) =>
        GetHoldersAsync(SystemRoleKeys.HeadSpecialEducationSupervisor, ct);

    public Task<IReadOnlyList<Guid>> GetOrganizationAdministratorsAsync(CancellationToken ct = default) =>
        GetHoldersAsync(SystemRoleKeys.OrganizationAdministrator, ct);

    public Task<bool> HoldsAdministratorRoleAsync(Guid userId, CancellationToken ct = default) =>
        db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive && db.Assignments.Any(a => a.UserId == userId
            && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive
                && (r.SystemKey == SystemRoleKeys.OrganizationAdministrator || r.SystemKey == SystemRoleKeys.PlatformAdministrator))), ct);

    private async Task<IReadOnlyList<Guid>> GetHoldersAsync(string systemRoleKey, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.IsActive && db.Assignments.Any(a => a.UserId == u.Id
            && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive && r.SystemKey == systemRoleKey)))
            .Select(u => u.Id).ToListAsync(ct);
}
