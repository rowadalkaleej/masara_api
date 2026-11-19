using SharedKernel;

namespace BuildingBlocks.Concurrency;

/// <summary>Optimistic concurrency: the client sent <c>If-Match: "&lt;version&gt;"</c> and the row has changed
/// since. The web app shows "reload" for this code.</summary>
public static class ConcurrencyErrors
{
    public const string ConflictCode = "common.concurrency_conflict";

    public static readonly Error Conflict =
        Error.Conflict(ConflictCode, "The record was changed by someone else. Reload and try again.");
}
