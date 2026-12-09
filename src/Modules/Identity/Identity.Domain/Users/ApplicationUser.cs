using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Identity.Domain.Users;

/// <summary>
/// A person who can sign in (BR-IAM-001). ASP.NET Core Identity's user columns (email, password hash,
/// security stamp, lockout counters) plus ours. Lockout is applied here, with the attempts and duration
/// read from Configuration per sign-in, rather than by Identity's static lockout options.
/// </summary>
internal sealed class ApplicationUser : IdentityUser<Guid>, IAuditable
{
    public const int FullNameMaxLength = 200;
    public const int EmailMaxLength = 256;
    public const int EmployeeCodeMaxLength = 20;
    public const int NationalIdMaxLength = 20;
    public const int JobTitleMaxLength = 100;
    public const int QualificationMaxLength = 200;

    // EF Core.
    private ApplicationUser()
    {
    }

    public string FullName { get; private set; } = string.Empty;
    public string? ProfileImageKey { get; private set; }
    public string? PreferredLanguage { get; private set; }

    /// <summary>The English name; <see cref="FullName"/> is the display (Arabic) name.</summary>
    public string? FullNameEn { get; private set; }

    public Gender? Gender { get; private set; }

    /// <summary>Employee number, upper case, unique in the organization when set.</summary>
    public string? EmployeeCode { get; private set; }

    /// <summary>Personal data: kept out of audit rows.</summary>
    [AuditIgnore]
    public string? NationalId { get; private set; }

    public string? JobTitle { get; private set; }
    public string? Qualification { get; private set; }
    public DateOnly? HireDate { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset? DeactivatedAt { get; private set; }
    public Guid? DeactivatedBy { get; private set; }
    public bool MustChangePassword { get; private set; }

    /// <summary>Changes whenever something that can alter this user's permissions changes; part of the
    /// permission cache key.</summary>
    public Guid AccessStamp { get; private set; }

    public DateTimeOffset? LastSignInAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    public static ApplicationUser Create(string email, string fullName, Guid? createdBy, DateTimeOffset now)
    {
        string trimmedEmail = email.Trim();
        return new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            Email = trimmedEmail,
            NormalizedEmail = NormalizeEmail(trimmedEmail),
            // Identity requires a user name; ours is the email.
            UserName = trimmedEmail,
            NormalizedUserName = NormalizeEmail(trimmedEmail),
            FullName = fullName.Trim(),
            IsActive = true,
            LockoutEnabled = true,
            SecurityStamp = NewStamp(),
            ConcurrencyStamp = NewStamp(),
            AccessStamp = Guid.CreateVersion7(),
            CreatedAt = now,
            CreatedBy = createdBy,
        };
    }

    /// <summary>The same normalization ASP.NET Core Identity's default lookup normalizer applies.</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToUpperInvariant();

    public bool IsLockedOutAt(DateTimeOffset now) => LockoutEnd is { } end && end > now;

    public void SetPasswordHash(string passwordHash, bool mustChange)
    {
        PasswordHash = passwordHash;
        MustChangePassword = mustChange;
    }

    /// <summary>Counts a wrong password. Returns <see langword="true"/> when this attempt reached
    /// <paramref name="maxFailedAttempts"/> and locked the account until <c>now + lockoutDuration</c>.</summary>
    public bool RegisterFailedSignIn(int maxFailedAttempts, TimeSpan lockoutDuration, DateTimeOffset now)
    {
        AccessFailedCount++;
        if (AccessFailedCount < maxFailedAttempts)
        {
            return false;
        }

        AccessFailedCount = 0;
        LockoutEnd = now + lockoutDuration;
        return true;
    }

    public void RegisterSuccessfulSignIn(DateTimeOffset now)
    {
        AccessFailedCount = 0;
        LockoutEnd = null;
        LastSignInAt = now;
    }

    public void Deactivate(Guid by, DateTimeOffset now)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        DeactivatedAt = now;
        DeactivatedBy = by;
        BumpAccessStamp();
    }

    public void Activate()
    {
        if (IsActive)
        {
            return;
        }

        IsActive = true;
        DeactivatedAt = null;
        DeactivatedBy = null;
        BumpAccessStamp();
    }

    public void BumpAccessStamp() => AccessStamp = Guid.CreateVersion7();

    /// <summary>PostgreSQL <c>xmin</c>; the API's <c>version</c>.</summary>
    public uint Version { get; private set; }

    public void UpdateProfile(string fullName, string? phoneNumber, string? preferredLanguage)
    {
        FullName = fullName.Trim();
        PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim();
        PreferredLanguage = string.IsNullOrWhiteSpace(preferredLanguage) ? null : preferredLanguage.Trim().ToLowerInvariant();
    }

    /// <summary>The sign-in identifier changes; the new address is unconfirmed until a link sent to it is used.</summary>
    public void ChangeEmail(string email)
    {
        string trimmed = email.Trim();
        if (string.Equals(NormalizeEmail(trimmed), NormalizedEmail, StringComparison.Ordinal))
        {
            Email = trimmed;
            UserName = trimmed;
            return;
        }

        Email = trimmed;
        UserName = trimmed;
        NormalizedEmail = NormalizeEmail(trimmed);
        NormalizedUserName = NormalizedEmail;
        EmailConfirmed = false;
    }

    public void SetProfileImage(string? key) => ProfileImageKey = key;

    /// <summary>The English name, which the user may also edit on their own profile.</summary>
    public void SetFullNameEn(string? fullNameEn) => FullNameEn = Clean(fullNameEn);

    /// <summary>Employment fields every person shares, whatever their role; set by administrators only.</summary>
    public void SetEmployment(Gender? gender, string? employeeCode, string? nationalId, string? jobTitle, string? qualification, DateOnly? hireDate)
    {
        Gender = gender;
        EmployeeCode = NormalizeEmployeeCode(employeeCode);
        NationalId = Clean(nationalId);
        JobTitle = Clean(jobTitle);
        Qualification = Clean(qualification);
        HireDate = hireDate;
    }

    public static string? NormalizeEmployeeCode(string? code) => Clean(code)?.ToUpperInvariant();

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A new security stamp ends every session started before it (the per-request check compares
    /// stamps): password change or reset, admin revoke.</summary>
    public void RotateSecurityStamp() => SecurityStamp = NewStamp();

    /// <summary>A password set through an invitation or reset link: the address is proven, the lockout
    /// cleared, every earlier session ended.</summary>
    public void CompletePasswordReset(string passwordHash)
    {
        PasswordHash = passwordHash;
        MustChangePassword = false;
        EmailConfirmed = true;
        AccessFailedCount = 0;
        LockoutEnd = null;
        RotateSecurityStamp();
    }

    /// <summary>A temporary password chosen by an administrator: it must be changed at the next sign-in.</summary>
    public void SetTemporaryPassword(string passwordHash)
    {
        PasswordHash = passwordHash;
        MustChangePassword = true;
        AccessFailedCount = 0;
        LockoutEnd = null;
        RotateSecurityStamp();
    }

    /// <summary>The user changed their own password: other sessions end, the current one is kept by the caller.</summary>
    public void ChangePassword(string passwordHash)
    {
        PasswordHash = passwordHash;
        MustChangePassword = false;
        RotateSecurityStamp();
    }

    private static string NewStamp() => Guid.NewGuid().ToString("N");
}
