using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;
using Identity.Domain;
using Identity.Domain.Access;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;
using Identity.Infrastructure.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using SharedKernel.People;

namespace Identity.Application.Features.Users;

/// <inheritdoc cref="IParentAccounts"/>
internal sealed class ParentAccounts(
    IdentityModuleDbContext db,
    PasswordLinks links,
    SecurityEventWriter events,
    ICurrentUser currentUser,
    TimeProvider clock) : IParentAccounts
{
    public async Task<ParentAccount?> FindAsync(string? nationalId, string? phone, string? email, CancellationToken ct = default)
    {
        string? id = Clean(nationalId);
        if (id is not null && await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NationalId == id, ct) is { } byId)
        {
            return await MapAsync(byId, ct);
        }

        if (PhoneNumbers.Normalize(phone) is { } normalized
            && await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedPhone == normalized, ct) is { } byPhone)
        {
            return await MapAsync(byPhone, ct);
        }

        string? mail = Clean(email);
        if (mail is null)
        {
            return null;
        }

        string normalizedEmail = ApplicationUser.NormalizeEmail(mail);
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct) is { } byEmail
            ? await MapAsync(byEmail, ct)
            : null;
    }

    public async Task<IReadOnlyList<ParentAccount>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        List<ApplicationUser> users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync(ct);
        (HashSet<Guid> parents, HashSet<Guid> staff) = await AccountsAsync(ids, ct);
        return [.. users.Select(u => Map(u, parents.Contains(u.Id), staff.Contains(u.Id)))];
    }

    public async Task<IReadOnlyList<Guid>> SearchAsync(IEnumerable<Guid> userIds, string search, CancellationToken ct = default) =>
        await Matching([.. userIds.Distinct()], search).Select(u => u.Id).ToListAsync(ct);

    public async Task<(IReadOnlyList<ParentAccount> Items, int Total)> PageAsync(
        IEnumerable<Guid> userIds, string? search, int skip, int take, string? sort = null, CancellationToken ct = default)
    {
        IQueryable<ApplicationUser> query = Matching([.. userIds.Distinct()], search);
        int total = await query.CountAsync(ct);
        List<ApplicationUser> page = total <= skip ? []
            : await query.OrderBy(PersonSort.Column<ApplicationUser>(sort, u => u.FullName, u => u.FullNameEn)).ThenBy(u => u.Id).Skip(skip).Take(take).ToListAsync(ct);
        (HashSet<Guid> parents, HashSet<Guid> staff) = await AccountsAsync([.. page.Select(u => u.Id)], ct);
        return ([.. page.Select(u => Map(u, parents.Contains(u.Id), staff.Contains(u.Id)))], total);
    }

    private IQueryable<ApplicationUser> Matching(Guid[] ids, string? search)
    {
        IQueryable<ApplicationUser> query = db.Users.AsNoTracking().Where(u => ids.Contains(u.Id));
        if (search?.Trim() is not { Length: > 0 } term)
        {
            return query;
        }

        string? phone = PhoneNumbers.Normalize(term);
        string upper = term.ToUpperInvariant();
        return query.Where(u =>
            EF.Functions.ILike(u.FullName, "%" + term + "%")
            || u.FullNameEn != null && EF.Functions.ILike(u.FullNameEn, "%" + term + "%")
            || u.NormalizedEmail!.Contains(upper)
            || u.NationalId == term
            || phone != null && u.NormalizedPhone == phone);
    }

    public async Task<Result<ParentAccount>> CreateAsync(ParentAccountInput input, bool grantAccess, CancellationToken ct = default)
    {
        if (Check(input) is { } invalid)
        {
            return invalid;
        }

        if (await TakenAsync(null, input, ct) is { } taken)
        {
            return taken;
        }

        DateTimeOffset now = clock.GetUtcNow();
        string fullName = ApplicationUser.JoinName(input.Person?.FirstNameAr, input.Person?.FatherNameAr, input.Person?.GrandfatherNameAr, input.Person?.FamilyNameAr)
            ?? input.Email!;
        var user = ApplicationUser.Create(input.Email!, fullName, currentUser.UserId, now, madeForGuardian: true);
        Apply(user, input);
        db.Users.Add(user);
        events.Record(SecurityEventType.UserCreated, user.Id, details: new { parent = true, invited = grantAccess });
        if (grantAccess)
        {
            await GrantAsync(user, now, ct);
        }

        await db.SaveChangesAsync(ct);
        if (grantAccess)
        {
            await links.IssueAsync(user, PasswordTokenPurpose.Invite, currentUser.UserId, ct);
            db.Outbox().Enqueue(new ParentInvited(Guid.CreateVersion7(), clock.GetUtcNow(), user.Id));
            await db.SaveChangesAsync(ct);
        }

        return Map(user, grantAccess, isStaff: false);
    }

    public async Task<Result<ParentAccount>> UpdateAsync(Guid userId, ParentAccountInput input, uint? expectedVersion, CancellationToken ct = default)
    {
        if (await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) is not { } user)
        {
            return IdentityErrors.UserNotFound;
        }

        if (expectedVersion is { } v && v != user.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        // Review fix C1: the email, phone and ID of a staff account are changed only on the Users page, where the staff
        // scope rules apply.
        if ((await AccountsAsync([user.Id], ct)).OfStaff.Contains(user.Id))
        {
            return IdentityErrors.ParentIsStaff;
        }

        if (Check(input) is { } invalid)
        {
            return invalid;
        }

        if (await TakenAsync(user.Id, input, ct) is { } taken)
        {
            return taken;
        }

        Apply(user, input);
        user.ChangeEmail(input.Email!);
        await db.SaveChangesAsync(ct);
        return await MapAsync(user, ct);
    }

    public async Task<Result> SetAccessAsync(Guid userId, bool hasAccess, CancellationToken ct = default)
    {
        if (await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) is not { } user)
        {
            return IdentityErrors.UserNotFound;
        }

        DateTimeOffset now = clock.GetUtcNow();
        Guid roleId = await ParentRoleIdAsync(ct);
        UserRoleAssignment? assignment = await db.Assignments.FirstOrDefaultAsync(a => a.UserId == userId && a.RoleId == roleId, ct);
        if (hasAccess)
        {
            if (assignment is not null && !user.DeactivatedBySystem)
            {
                return Result.Success();
            }

            if (assignment is null)
            {
                await GrantAsync(user, now, ct);
            }

            // Review fix M1: only a deactivation the system made (no current child) is undone here; a user an
            // administrator deactivated stays deactivated until they are activated on the Users page.
            if (user.DeactivatedBySystem)
            {
                user.Activate();
                events.Record(SecurityEventType.UserActivated, user.Id);
            }

            await db.SaveChangesAsync(ct);
            if (user.PasswordHash is null && user.IsActive)
            {
                await links.IssueAsync(user, PasswordTokenPurpose.Invite, currentUser.UserId, ct);
                db.Outbox().Enqueue(new ParentInvited(Guid.CreateVersion7(), clock.GetUtcNow(), user.Id));
                await db.SaveChangesAsync(ct);
            }

            return Result.Success();
        }

        if (assignment is null)
        {
            return Result.Success();
        }

        db.Assignments.Remove(assignment);
        events.Record(SecurityEventType.RoleUnassigned, user.Id, ScopeType.Platform, null, new { roleId });
        user.BumpAccessStamp();
        if (!await db.Assignments.AnyAsync(a => a.UserId == userId && a.Id != assignment.Id, ct)
            && !await db.SupervisorAppointments.AnyAsync(a => a.UserId == userId, ct))
        {
            user.Deactivate(ApplicationUser.SystemActor, now);
            events.Record(SecurityEventType.UserDeactivated, user.Id, details: new { reason = "no_children_with_access" });
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlySet<Guid>> WhoKeepTheirAccountAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        HashSet<Guid> staff = (await AccountsAsync(ids, ct)).OfStaff;
        // An assignment is deleted with the role that is taken away. The audit log is what remembers it.
        staff.UnionWith(await db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT (v.assignment ->> 'UserId')::uuid AS "Value"
            FROM shared.audit_logs a CROSS JOIN LATERAL (VALUES (a.old_values), (a.new_values)) v(assignment)
            WHERE a.entity_name = 'UserRoleAssignment' AND (v.assignment ->> 'UserId')::uuid = ANY ({ids})
                AND NOT EXISTS (SELECT 1 FROM identity.roles r WHERE r."Id" = (v.assignment ->> 'RoleId')::uuid AND r."SystemKey" = {ParentRole.SystemKey})
            """).ToListAsync(ct));
        return staff;
    }

    public async Task<string?> EraseAsync(Guid userId, DateTimeOffset at, CancellationToken ct = default)
    {
        if ((await WhoKeepTheirAccountAsync([userId], ct)).Contains(userId))
        {
            throw new InvalidOperationException("The account of present, former or appointed staff is not erased with a student.");
        }

        await AmbientTransactions.EnlistAsync(db, ct);
        var user = await db.Users.Where(u => u.Id == userId).Select(u => new { u.Email, u.NormalizedEmail, u.PhoneNumber, u.ProfileImageKey }).SingleOrDefaultAsync(ct);
        if (user is null)
        {
            return null;
        }

        // A sign-in that failed names what was typed, and not always the user.
        string[] typed = [.. new[] { user.Email, user.NormalizedEmail, user.PhoneNumber }.OfType<string>()];
        await db.SecurityEvents.Where(e => e.ActorUserId == userId || e.TargetUserId == userId || e.TargetEmail != null && typed.Contains(e.TargetEmail))
            .ExecuteUpdateAsync(e => e.SetProperty(x => x.TargetEmail, (string?)null).SetProperty(x => x.IpAddress, (System.Net.IPAddress?)null)
                .SetProperty(x => x.UserAgent, (string?)null).SetProperty(x => x.Details, (string?)null), ct);
        await db.Sessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(ct);
        await db.PasswordResetTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(ct);
        await db.Assignments.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct);
        await db.SupervisorAppointments.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct);
        await db.SupervisorAppointmentDeclines.Where(d => d.UserId == userId).ExecuteDeleteAsync(ct);
        // The log has the reason of a decline too, and a student's own entries do not lead to it.
        await db.Database.ExecuteSqlAsync($"""
            UPDATE shared.audit_logs SET old_values = NULL, new_values = NULL, changed_columns = NULL, entity_id = NULL, request_path = NULL
            WHERE entity_name IN ('SupervisorAppointment', 'SupervisorAppointmentDecline') AND coalesce(new_values, old_values) ->> 'UserId' = {userId.ToString()}
            """, ct);
        // SQL, because EF deletes no rows that are split over two tables. The database takes the claims, logins, tokens and sign-ins along.
        await db.Database.ExecuteSqlAsync($"""DELETE FROM identity.users WHERE "Id" = {userId}""", ct);
        db.ErasedAccounts.Add(new ErasedAccount { Id = userId, ErasedAt = at });
        await db.SaveChangesAsync(ct);
        return user.ProfileImageKey;
    }

    /// <summary>Whether the user holds the Parent role.</summary>
    public static async Task<bool> IsParentAsync(IdentityModuleDbContext db, Guid userId, CancellationToken ct) =>
        await db.Assignments.AnyAsync(a => a.UserId == userId && db.Roles.Any(r => r.Id == a.RoleId && r.SystemKey == ParentRole.SystemKey), ct);

    private async Task GrantAsync(ApplicationUser user, DateTimeOffset now, CancellationToken ct)
    {
        Guid roleId = await ParentRoleIdAsync(ct);
        db.Assignments.Add(UserRoleAssignment.Create(user.Id, roleId, ScopeType.Platform, null, currentUser.UserId, now));
        events.Record(SecurityEventType.RoleAssigned, user.Id, ScopeType.Platform, null, new { roleId });
        user.BumpAccessStamp();
    }

    private async Task<Guid> ParentRoleIdAsync(CancellationToken ct) =>
        await db.Roles.Where(r => r.SystemKey == ParentRole.SystemKey).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct)
        ?? throw new InvalidOperationException("The Parent system role is missing; the Identity seeder creates it at start-up.");

    private static Error? Check(ParentAccountInput input)
    {
        bool emailOk = Clean(input.Email) is { Length: <= ApplicationUser.EmailMaxLength } e && e.Contains('@') && !e.StartsWith('@') && !e.EndsWith('@');
        if (!emailOk || PhoneNumbers.Normalize(input.Phone) is null)
        {
            return IdentityErrors.ParentContactRequired;
        }

        if (input.Gender is not null && !(Enum.TryParse(input.Gender, ignoreCase: true, out Gender g) && Enum.IsDefined(g)))
        {
            return Error.BadRequest("validation.invalid", "Gender must be Male or Female.");
        }

        if (input.Person is { } person && new PersonFieldsValidator().Validate(person) is { IsValid: false } result)
        {
            return Error.BadRequest(result.Errors[0].ErrorCode, result.Errors[0].ErrorMessage);
        }

        return Clean(input.NationalId) is { Length: > ApplicationUser.NationalIdMaxLength }
            ? Error.BadRequest("validation.invalid", "The ID number is too long.")
            : null;
    }

    private async Task<Error?> TakenAsync(Guid? userId, ParentAccountInput input, CancellationToken ct)
    {
        string normalizedEmail = ApplicationUser.NormalizeEmail(input.Email!);
        return await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail && u.Id != userId, ct)
            ? IdentityErrors.EmailTaken
            : await UserUniqueness.CheckAsync(db, userId, input.Phone, input.NationalId, ct);
    }

    private static void Apply(ApplicationUser user, ParentAccountInput input)
    {
        user.UpdateProfile(user.FullName, input.Phone, input.PreferredLanguage);
        user.SetEmployment(
            Enum.TryParse(input.Gender, ignoreCase: true, out Gender g) ? g : null,
            user.EmployeeCode, input.NationalId, input.Occupation, user.Qualification, user.HireDate);
        if (input.Person is { } person)
        {
            user.SetPerson(person.ToDetails());
        }
    }

    /// <summary>Who among <paramref name="userIds"/> holds the Parent role, and whose account is one of the staff: who works as staff, and whose
    /// appointment as Supervisor waits. It says who changes, deactivates and erases the account, and never what somebody may do.</summary>
    private async Task<(HashSet<Guid> Parents, HashSet<Guid> OfStaff)> AccountsAsync(Guid[] userIds, CancellationToken ct)
    {
        (HashSet<Guid> parents, HashSet<Guid> ofStaff) = await HoldersAsync(userIds, ct);
        ofStaff.UnionWith(await db.SupervisorAppointments.Where(a => userIds.Contains(a.UserId)).Select(a => a.UserId).ToListAsync(ct));
        return (parents, ofStaff);
    }

    /// <summary>Who among <paramref name="userIds"/> holds the Parent role, and who works as staff, by any other role.</summary>
    private async Task<(HashSet<Guid> Parents, HashSet<Guid> Staff)> HoldersAsync(Guid[] userIds, CancellationToken ct)
    {
        Guid? roleId = await db.Roles.Where(r => r.SystemKey == ParentRole.SystemKey).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        var rows = await db.Assignments.AsNoTracking().Where(a => userIds.Contains(a.UserId))
            .Select(a => new { a.UserId, a.RoleId }).ToListAsync(ct);
        return ([.. rows.Where(r => r.RoleId == roleId).Select(r => r.UserId)], [.. rows.Where(r => r.RoleId != roleId).Select(r => r.UserId)]);
    }

    private async Task<ParentAccount> MapAsync(ApplicationUser user, CancellationToken ct)
    {
        (HashSet<Guid> parents, HashSet<Guid> staff) = await AccountsAsync([user.Id], ct);
        return Map(user, parents.Contains(user.Id), staff.Contains(user.Id));
    }

    // A staff member's ID number, occupation, gender and personal fields stay on the Users page (review fix C1).
    private static ParentAccount Map(ApplicationUser u, bool hasParentRole, bool isStaff) => new(
        u.Id, u.FullName, u.FullNameEn, u.Email ?? string.Empty, u.PhoneNumber, u.IsActive, hasParentRole,
        InvitationPending: u.PasswordHash == null,
        isStaff ? null : u.Gender?.ToString(),
        isStaff ? null : u.NationalId,
        isStaff ? null : u.JobTitle,
        isStaff ? new PersonFields() : u.ToPerson(),
        u.Version, u.PreferredLanguage, isStaff);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
