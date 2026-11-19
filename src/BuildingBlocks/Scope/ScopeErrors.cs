using SharedKernel;

namespace BuildingBlocks.Scope;

public static class ScopeErrors
{
    /// <summary>Deliberately the same shape as "does not exist": a caller outside the branch learns
    /// nothing about what is in it.</summary>
    public static readonly Error NotFound =
        Error.NotFound("common.not_found", "The requested resource was not found.");
}
