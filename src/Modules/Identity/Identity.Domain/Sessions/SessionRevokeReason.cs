namespace Identity.Domain.Sessions;

/// <summary>Why a session ended early. Stored as text.</summary>
internal enum SessionRevokeReason
{
    SignOut,
    ByUser,
    ByAdmin,
    PasswordChanged,
    UserDeactivated,
    RefreshReused,
    BranchAccessLost,
}
