using BuildingBlocks;
using Conversations.Application.Core;
using Identity.Contracts.Users;

namespace Conversations.Application.BranchInbox;

/// <summary>The Organization Administrators: they read the audit of any conversation, and take part in none.</summary>
internal sealed class OrganizationAdministratorsSource(IUserDirectory users, ICurrentUser currentUser) : IAuditReaderSource
{
    public async Task<bool> IncludesCallerAsync(CancellationToken ct) =>
        currentUser.UserId is { } me && await users.HoldsOrganizationAdministratorRoleAsync(me, ct);
}
