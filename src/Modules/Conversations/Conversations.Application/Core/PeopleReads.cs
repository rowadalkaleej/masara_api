using Conversations.Contracts;
using Identity.Contracts.Users;

namespace Conversations.Application.Core;

internal sealed class PeopleReads(IUserDirectory users)
{
    /// <summary>The users by id, as conversations name them. Without those whose account was erased: a guardian who was taken off the student can have written or
    /// read here.</summary>
    public async Task<Dictionary<Guid, ConversationPerson>> GetAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await users.GetManyAsync(ids, ct)).ToDictionary(u => u.Id, u => new ConversationPerson(u.Id, u.FullName, u.FullNameEn));
}
