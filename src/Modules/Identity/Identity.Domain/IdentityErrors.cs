using SharedKernel;

namespace Identity.Domain;

/// <summary>Identity's stable error codes; the web app translates each one.</summary>
internal static class IdentityErrors
{
    /// <summary>Unknown email or wrong password: deliberately the same error for both.</summary>
    public static readonly Error InvalidCredentials =
        Error.Unauthorized("auth.invalid_credentials", "The email or password is incorrect.");

    public static Error LockedOut(TimeSpan remaining) =>
        Error.Unauthorized("auth.locked_out", "The account is locked after too many failed sign-in attempts.")
            .WithExtension("retryAfterSeconds", (int)Math.Max(1, Math.Ceiling(remaining.TotalSeconds)));

    public static readonly Error Inactive =
        Error.Unauthorized("auth.inactive", "The account is deactivated.");

    /// <summary>For a guardian whose only children are suspended. It does not say of whom or why.</summary>
    public static readonly Error GuardianAccessPaused =
        Error.Unauthorized("auth.guardian_access_paused", "Your access is paused for now. Please contact the school.");

    /// <summary>Missing, unknown, revoked or expired refresh token.</summary>
    public static readonly Error SessionExpired =
        Error.Unauthorized("auth.session_expired", "The session has ended. Sign in again.");

    /// <summary>A refresh token that was already rotated: the whole sign-in is revoked.</summary>
    public static readonly Error RefreshReused =
        Error.Unauthorized("auth.refresh_reused", "The session has ended. Sign in again.");

    public static readonly Error UserNotFound =
        Error.NotFound("identity.users.not_found", "The user was not found.");

    public static readonly Error BranchNotAccessible =
        Error.Forbidden("identity.scope.branch_not_accessible", "You cannot work in this branch.");

    /// <summary>Every request to the Guardian portal, and every sign-in as a guardian, while it is closed for everybody.</summary>
    public static readonly Error GuardianPortalClosed =
        Error.Forbidden("identity.guardian_portal.closed", "The Guardian portal is closed for now.");

    public static readonly Error PasswordChangeRequired =
        Error.Forbidden("identity.auth.password_change_required", "Change your password to continue.");

    /// <summary>The caller tried to grant permissions, or act in a scope, beyond their own (BR-014).</summary>
    public static readonly Error DelegationExceedsScope =
        Error.Forbidden("identity.delegation.exceeds_scope", "You cannot grant more access than you hold.");

    public static readonly Error RoleNotFound =
        Error.NotFound("identity.roles.not_found", "The role was not found.");

    public static readonly Error RoleNameTaken =
        Error.Conflict("identity.roles.name_taken", "A role with this name already exists.");

    public static Error UnknownPermissions(IEnumerable<string> codes) =>
        Error.BadRequest("identity.roles.permission_unknown", "One or more permissions do not exist.")
            .WithExtension("permissions", codes.ToArray());

    public static Error PermissionsAboveLevel(IEnumerable<string> codes) =>
        Error.BadRequest("identity.roles.permission_level", "One or more permissions cannot be held at this role's level.")
            .WithExtension("permissions", codes.ToArray());

    public static readonly Error SystemRoleLocked =
        Error.Conflict("identity.roles.system_locked", "This system role cannot be changed.");

    public static readonly Error RoleCannotBeDeactivated =
        Error.Conflict("identity.roles.cannot_deactivate", "This role cannot be deactivated.");

    public static readonly Error AssignmentNotFound =
        Error.NotFound("identity.access.not_found", "The assignment was not found.");

    public static readonly Error AlreadyAssigned =
        Error.Conflict("identity.access.already_assigned", "The user already holds this role in this scope.");

    public static readonly Error AlreadyWaiting =
        Error.Conflict("identity.access.already_waiting", "The appointment of this user in this branch already waits for the Branch Manager.");

    /// <summary>Also for one that was decided or withdrawn meanwhile, and for whoever may not decide it.</summary>
    public static readonly Error AppointmentNotFound =
        Error.NotFound("identity.supervisor_appointments.not_found", "The waiting appointment was not found.");

    public static readonly Error AppointmentUserInactive =
        Error.Conflict("identity.supervisor_appointments.user_inactive", "The account of the appointed user is deactivated. It has to be activated first.");

    public static readonly Error RoleInactive =
        Error.Conflict("identity.access.role_inactive", "A deactivated role cannot be assigned.");

    public static readonly Error BranchRequired =
        Error.BadRequest("identity.access.branch_required", "Choose the branch for a branch-level role.");

    public static readonly Error LastPlatformAdministrator =
        Error.Conflict("identity.access.last_platform_admin", "At least one active platform administrator must remain.");

    public static readonly Error EmailTaken =
        Error.Conflict("identity.users.email_taken", "Another user already uses this email.");

    public static readonly Error PhoneTaken =
        Error.Conflict("identity.users.phone_taken", "Another user has this phone number.");

    public static readonly Error NationalIdTaken =
        Error.Conflict("identity.users.national_id_taken", "Another user has this ID number.");

    public static readonly Error RoleSystemManaged = Error.Conflict("identity.roles.system_managed", "The Parent role is given and removed with the student's guardians.");
    public static readonly Error CodeInvalid = Error.BadRequest("identity.me.code_invalid", "The code is wrong or has expired.");
    public static readonly Error PhoneInvalid = Error.BadRequest("identity.me.phone_invalid", "Enter a valid phone number.");
    public static readonly Error PhoneChangeNeedsCode = Error.Conflict("identity.me.phone_change_needs_code", "Your phone is your sign-in name: change it with the code sent to the new phone.");
    public static readonly Error ParentContactRequired =
        Error.BadRequest("identity.parents.contact_required", "A parent needs a valid email and a valid phone number.");

    /// <summary>Review fix C1: the guardian screens change only parent accounts; a staff member's account is
    /// changed on the Users page, under the staff scope rules.</summary>
    public static readonly Error ParentIsStaff =
        Error.Conflict("identity.parents.staff_account", "This account belongs to a staff member. Change it on the Users page.");

    public static readonly Error EmployeeCodeTaken =
        Error.Conflict("identity.users.employee_code_taken", "Another user already has this employee code.");

    public static readonly Error CannotDeactivateSelf =
        Error.Conflict("identity.users.cannot_deactivate_self", "You cannot deactivate your own account.");

    public static readonly Error SessionNotFound =
        Error.NotFound("identity.sessions.not_found", "The session was not found.");

    /// <summary>Unknown, used or expired invitation or reset link: one error for all three.</summary>
    public static readonly Error InvalidResetToken =
        Error.BadRequest("auth.reset_token_invalid", "This link is no longer valid. Ask for a new one.");

    public static readonly Error WrongCurrentPassword =
        Error.BadRequest("auth.current_password_invalid", "The current password is incorrect.");

    public static Error WeakPassword(IEnumerable<string> codes) =>
        Error.BadRequest("auth.password_policy", "The password does not meet the password policy.")
            .WithExtension("rules", codes.ToArray());

    public static readonly Error AssignmentRequired =
        Error.BadRequest("identity.users.assignment_required", "Give the new user at least one role you may assign.");

    public static readonly Error UserInactive =
        Error.Conflict("identity.users.inactive", "The user is deactivated. Activate the account first.");

    public static readonly Error ImageType =
        Error.BadRequest("identity.me.image_type", "The image must be a PNG, JPEG or WebP file.");

    public static readonly Error ImageTooLarge =
        Error.BadRequest("identity.me.image_too_large", "The image must be 2 MB or smaller.");

    public static readonly Error ImageNotFound =
        Error.NotFound("identity.me.image_not_found", "There is no profile image.");

    public static readonly Error AuditOrganizationWideOnly =
        Error.Forbidden("identity.audit.organization_wide_only", "The audit log needs audit access for the whole organization.");
}
