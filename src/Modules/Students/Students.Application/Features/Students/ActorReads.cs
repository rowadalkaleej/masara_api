using Identity.Contracts.Parents;
using Identity.Contracts.Users;

namespace Students.Application.Features.Students;

/// <summary>Names who did something with a student, by the rule of <see cref="IVisibleUsers"/> in the branch where the student is now.</summary>
internal sealed class ActorReads(IUserDirectory users, IVisibleUsers visible, ILinkedGuardians guardians)
{
    /// <summary>For the caller to be told of. Who may be named is asked once for each branch. Of a student who is gone nobody is named.</summary>
    public async Task<ActorNames> VisibleAsync(IEnumerable<(Guid? Branch, Guid? User)> actors, CancellationToken ct)
    {
        ILookup<Guid, Guid> byBranch = actors.Where(a => a is { Branch: not null, User: not null }).Distinct().ToLookup(a => a.Branch!.Value, a => a.User!.Value);
        IReadOnlySet<Guid> parents = await guardians.AmongAsync(byBranch.SelectMany(b => b).Distinct(), ct);
        Dictionary<Guid, IReadOnlySet<Guid>> known = [];
        foreach (IGrouping<Guid, Guid> inBranch in byBranch)
        {
            known[inBranch.Key] = await visible.AmongAsync(inBranch.Key, [.. inBranch], parents, ct);
        }

        return new ActorNames(await NamesAsync(known.Values.SelectMany(k => k), ct), known);
    }

    /// <summary>For a caller who is told of everybody.</summary>
    public async Task<ActorNames> AllAsync(IEnumerable<(Guid? Branch, Guid? User)> actors, CancellationToken ct) =>
        new(await NamesAsync(actors.Select(a => a.User).OfType<Guid>(), ct), null);

    private async Task<Dictionary<Guid, UserSummary>> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await users.GetManyAsync(ids.Distinct(), ct)).ToDictionary(u => u.Id);
}

/// <param name="names">Of those who may be named somewhere.</param>
/// <param name="known">For each branch, who may be named there. Null when everybody may.</param>
internal sealed class ActorNames(Dictionary<Guid, UserSummary> names, Dictionary<Guid, IReadOnlySet<Guid>>? known)
{
    /// <summary>Who did it, or that somebody did it who is not named. Neither when nobody did.</summary>
    public ActorName Of(Guid? branch, Guid? user) =>
        user is not { } id ? new(null, null, IsHidden: false)
        : (known is null || branch is { } b && known[b].Contains(id)) && names.TryGetValue(id, out UserSummary? found) ? new(found.FullName, found.FullNameEn, IsHidden: false)
        : new(null, null, IsHidden: true);
}

/// <param name="NameEn">The English name, when the user has one.</param>
internal sealed record ActorName(string? Name, string? NameEn, bool IsHidden);
