using BuildingBlocks.Definitions;
using Identity.Contracts.Users;

namespace Identity.Infrastructure.Users;

/// <summary>User display names for the definition engine (reviewer, revision author).</summary>
internal sealed class UserNameLookup(IUserDirectory users) : IUserNameLookup
{
    public async Task<IReadOnlyDictionary<Guid, UserDisplayName>> GetNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        return ids.Length == 0
            ? new Dictionary<Guid, UserDisplayName>()
            : (await users.GetManyAsync(ids, ct)).ToDictionary(u => u.Id, u => new UserDisplayName(u.FullName, u.FullNameEn));
    }
}
