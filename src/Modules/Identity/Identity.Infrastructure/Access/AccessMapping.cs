using Identity.Contracts.Access;
using Identity.Domain.Access;

namespace Identity.Infrastructure.Access;

internal static class AccessMapping
{
    public static AccessLevel ToContract(this ScopeType scope) => scope switch
    {
        ScopeType.Platform => AccessLevel.Platform,
        _ => AccessLevel.Branch,
    };

    public static ScopeType ToDomain(this AccessLevel level) => level switch
    {
        AccessLevel.Platform => ScopeType.Platform,
        _ => ScopeType.Branch,
    };
}
