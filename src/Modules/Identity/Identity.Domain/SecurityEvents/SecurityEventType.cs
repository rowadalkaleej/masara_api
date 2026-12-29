namespace Identity.Domain.SecurityEvents;

/// <summary>Security activity types (see the auditing design). Stored as text.</summary>
internal enum SecurityEventType
{
    LoginSucceeded,
    LoginFailed,
    LoggedOut,
    SessionRevoked,
    AccountLockedOut,
    PasswordChanged,
    PasswordResetRequested,
    PasswordResetCompleted,
    PasswordResetByAdmin,
    UserCreated,
    UserActivated,
    UserDeactivated,
    RoleAssigned,
    RoleUnassigned,
    RolePermissionsChanged,
    RoleCreated,
    RoleDeactivated,
    AccessRevokedByAdmin,
    RoleActivated,
    RoleUpdated,
    SupervisorAppointmentAsked,
    SupervisorAppointmentApproved,
    SupervisorAppointmentDeclined,
    SupervisorAppointmentWithdrawn,
}

/// <summary>The <c>reason</c> recorded on <see cref="SecurityEventType.LoginFailed"/>.</summary>
internal static class LoginFailureReasons
{
    public const string UnknownUser = "unknown_user";
    public const string BadPassword = "bad_password";
    public const string LockedOut = "locked_out";
    public const string Inactive = "inactive";
    public const string GuardianAccessPaused = "guardian_access_paused";
}
