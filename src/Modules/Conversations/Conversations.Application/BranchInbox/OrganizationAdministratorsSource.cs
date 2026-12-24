using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using Identity.Contracts.Users;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The Organization Administrators, for a student of any branch, a deactivated one included.</summary>
internal sealed class OrganizationAdministratorsSource(IUserDirectory users, ICurrentUser currentUser) : IParticipantSource
{
    public string Key => ParticipantSources.OrganizationAdministrators;

    public string AuthorRole => "OrganizationAdministrator";

    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await users.GetOrganizationAdministratorsAsync(ct)).Contains(me);

    /// <summary>Nothing about the student stands in the way; that they only read is on the participant.</summary>
    public Task<Result> MayWriteAsync(Guid studentId, CancellationToken ct) => Task.FromResult(Result.Success());

    public async Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct) =>
        await users.GetOrganizationAdministratorsAsync(ct);

    /// <summary>Nobody: they look when they want to.</summary>
    public Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) =>
        Task.FromResult<IReadOnlyCollection<Guid>>([]);
}
