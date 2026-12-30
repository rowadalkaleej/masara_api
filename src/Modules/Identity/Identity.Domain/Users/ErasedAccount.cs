namespace Identity.Domain.Users;

/// <summary>That an account was here and was erased (masara_docs, ADR 1): the bare id, and when. A history that still holds the id can say that the
/// account is gone. Nothing else belongs here.</summary>
internal sealed class ErasedAccount
{
    public required Guid Id { get; init; }
    public required DateTimeOffset ErasedAt { get; init; }
}
