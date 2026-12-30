using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Identity.Application.Features.Users;
using Identity.Contracts.Access;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;
using Identity.Domain;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.SecurityEvents;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Permissions;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Identity.Application.Features.Access;

internal static class SupervisorAppointments
{
    /// <summary>The appointment as last saved, locked until the command's transaction ends, or null: once one decision or
    /// withdrawal is saved, the next finds nothing.</summary>
    public static async Task<SupervisorAppointment?> LockAsync(IdentityModuleDbContext db, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM identity.supervisor_appointments WHERE \"Id\" = {id} FOR UPDATE", ct);
        return await db.SupervisorAppointments.SingleOrDefaultAsync(a => a.Id == id, ct);
    }

    /// <summary>The branches the caller is the Branch Manager of and may work in.</summary>
    public static async Task<IReadOnlyList<Guid>> BranchesToDecideInAsync(
        IUserDirectory users, ScopeContext scope, ICurrentUser currentUser, CancellationToken ct)
    {
        List<Guid> branches = [];
        foreach (Guid branch in await users.GetBranchesManagedByAsync(currentUser.UserId ?? Guid.Empty, ct))
        {
            if (await scope.CanAccessBranchAsync(branch, null, ct))
            {
                branches.Add(branch);
            }
        }

        return branches;
    }

    /// <summary>The appointment, locked as by <see cref="LockAsync"/>, or null when it is gone or the caller may not decide it.</summary>
    public static async Task<SupervisorAppointment?> LockToDecideAsync(
        IdentityModuleDbContext db, IUserDirectory users, ScopeContext scope, ICurrentUser currentUser, Guid id, CancellationToken ct) =>
        await LockAsync(db, id, ct) is { } appointment
            && (await BranchesToDecideInAsync(users, scope, currentUser, ct)).Contains(appointment.BranchId)
            ? appointment
            : null;

    public static async Task<IReadOnlyList<WaitingAppointment>> ReadAsync(
        IdentityModuleDbContext db, IUserDirectory users, IBranchDirectory directory, IQueryable<SupervisorAppointment> appointments, CancellationToken ct)
    {
        var rows = await (
            from a in appointments.AsNoTracking()
            join u in db.Users.AsNoTracking() on a.UserId equals u.Id
            join appointer in db.Users.AsNoTracking() on a.AppointedBy equals appointer.Id
            orderby a.AppointedAt, a.Id
            select new
            {
                a.Id,
                a.BranchId,
                a.AppointedAt,
                User = new AppointmentPerson(u.Id, u.FullName, u.FullNameEn),
                UserIsActive = u.IsActive,
                AppointedBy = new AppointmentPerson(appointer.Id, appointer.FullName, appointer.FullNameEn),
            }).ToListAsync(ct);
        var branches = (await directory.GetManyAsync(rows.Select(r => r.BranchId), ct))
            .ToDictionary(b => b.Id, b => new SupervisorBranch(b.Id, b.Code, b.NameAr, b.NameEn, b.IsActive));
        IReadOnlySet<Guid> managed = await users.GetBranchesWithManagerAsync(rows.Select(r => r.BranchId), ct);
        return [.. rows.Select(r => new WaitingAppointment(
            r.Id, r.User, r.UserIsActive, branches[r.BranchId], managed.Contains(r.BranchId), r.AppointedBy, r.AppointedAt))];
    }
}

internal sealed class ListAppointmentsToDecideHandler(
    IdentityModuleDbContext db, ScopeContext scope, IUserDirectory users, IBranchDirectory branches, ICurrentUser currentUser)
    : IQueryHandler<ListAppointmentsToDecideQuery, IReadOnlyList<WaitingAppointment>>
{
    public async Task<Result<IReadOnlyList<WaitingAppointment>>> HandleAsync(ListAppointmentsToDecideQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<Guid> mine = await SupervisorAppointments.BranchesToDecideInAsync(users, scope, currentUser, ct);
        return Result.Success(await SupervisorAppointments.ReadAsync(
            db, users, branches, db.SupervisorAppointments.Where(a => mine.Contains(a.BranchId)), ct));
    }
}

internal sealed class ApproveAppointmentHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    IUserDirectory users,
    ICurrentUser currentUser,
    AccessStamps stamps,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<ApproveAppointmentCommand>
{
    public async Task<Result> HandleAsync(ApproveAppointmentCommand command, CancellationToken ct = default)
    {
        if (await SupervisorAppointments.LockToDecideAsync(db, users, scope, currentUser, command.Id, ct) is not { } appointment)
        {
            return IdentityErrors.AppointmentNotFound;
        }

        Role role = await db.Roles.SingleAsync(r => r.SystemKey == SystemRoleKeys.SpecialEducationSupervisor, ct);
        if (!role.IsActive)
        {
            return IdentityErrors.RoleInactive;
        }

        // Locked, so that a deactivation on its way is over.
        if (await UserLock.LockAsync(db, appointment.UserId, ct) is not { IsActive: true })
        {
            return IdentityErrors.AppointmentUserInactive;
        }

        DateTimeOffset now = clock.GetUtcNow();
        db.Assignments.Add(UserRoleAssignment.Create(
            appointment.UserId, role.Id, ScopeType.Branch, appointment.BranchId, appointment.AppointedBy, now));
        db.SupervisorAppointments.Remove(appointment);
        events.Record(SecurityEventType.SupervisorAppointmentApproved, appointment.UserId, ScopeType.Branch, appointment.BranchId);
        events.Record(SecurityEventType.RoleAssigned, appointment.UserId, ScopeType.Branch, appointment.BranchId, new { roleId = role.Id });
        db.Outbox().Enqueue(new SupervisorAppointmentDecided(
            Guid.CreateVersion7(), now, appointment.Id, appointment.UserId, appointment.BranchId, appointment.AppointedBy,
            currentUser.UserId ?? Guid.Empty, IsApproved: true, Reason: null));
        await db.SaveChangesAsync(ct);
        await stamps.BumpUserAsync(appointment.UserId, ct);
        return Result.Success();
    }
}

internal sealed class DeclineAppointmentHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    IUserDirectory users,
    ICurrentUser currentUser,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<DeclineAppointmentCommand>
{
    public async Task<Result> HandleAsync(DeclineAppointmentCommand command, CancellationToken ct = default)
    {
        if (await SupervisorAppointments.LockToDecideAsync(db, users, scope, currentUser, command.Id, ct) is not { } appointment)
        {
            return IdentityErrors.AppointmentNotFound;
        }

        string reason = command.Reason!.Trim();
        Guid by = currentUser.UserId ?? Guid.Empty;
        DateTimeOffset now = clock.GetUtcNow();
        db.SupervisorAppointments.Remove(appointment);
        db.SupervisorAppointmentDeclines.Add(SupervisorAppointmentDecline.Of(appointment, reason, by, now));
        events.Record(SecurityEventType.SupervisorAppointmentDeclined, appointment.UserId, ScopeType.Branch, appointment.BranchId, new { reason });
        db.Outbox().Enqueue(new SupervisorAppointmentDecided(
            Guid.CreateVersion7(), now, appointment.Id, appointment.UserId, appointment.BranchId, appointment.AppointedBy, by, IsApproved: false, reason));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class DeclineAppointmentValidator : AbstractValidator<DeclineAppointmentCommand>
{
    public DeclineAppointmentValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(SupervisorAppointmentDecline.ReasonMaxLength);
}

internal sealed class WithdrawAppointmentHandler(
    IdentityModuleDbContext db,
    ScopeContext scope,
    ILinkedGuardians guardians,
    PermissionCatalog catalog,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<WithdrawAppointmentCommand>
{
    public async Task<Result> HandleAsync(WithdrawAppointmentCommand command, CancellationToken ct = default)
    {
        SupervisorAppointment? appointment = await SupervisorAppointments.LockAsync(db, command.AppointmentId, ct);
        if (appointment is null || appointment.UserId != command.UserId
            || !await (await UserVisibility.ForAccessAsync(db, scope, guardians, ct)).AnyAsync(u => u.Id == command.UserId, ct))
        {
            return IdentityErrors.AppointmentNotFound;
        }

        Role role = await db.Roles.Include(r => r.Permissions).SingleAsync(r => r.SystemKey == SystemRoleKeys.SpecialEducationSupervisor, ct);
        if (!await AccessQueries.MayDelegateAsync(scope, catalog, role, ScopeType.Branch, appointment.BranchId, ct))
        {
            return IdentityErrors.DelegationExceedsScope;
        }

        db.SupervisorAppointments.Remove(appointment);
        events.Record(SecurityEventType.SupervisorAppointmentWithdrawn, appointment.UserId, ScopeType.Branch, appointment.BranchId);
        db.Outbox().Enqueue(new SupervisorAppointmentWithdrawn(Guid.CreateVersion7(), clock.GetUtcNow(), appointment.Id));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
