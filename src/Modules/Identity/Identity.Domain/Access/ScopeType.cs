namespace Identity.Domain.Access;

/// <summary>Where a role applies: the whole organization (Platform: every branch) or one branch. A role's
/// <c>Level</c> and an assignment's scope use the same values. Stored as text.</summary>
internal enum ScopeType
{
    Platform,
    Branch,
}
