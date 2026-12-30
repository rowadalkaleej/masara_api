using Microsoft.AspNetCore.Identity;
using SharedKernel;
using SharedKernel.People;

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
    public const int NamePartMaxLength = 50;
    public const int EmployerMaxLength = 200;
    public const int PhoneMaxLength = 32;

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

    // Person fields (students plan S2): parents are users with these, and every role may use them.
    public string? FirstNameAr { get; private set; }
    public string? FatherNameAr { get; private set; }
    public string? GrandfatherNameAr { get; private set; }
    public string? FamilyNameAr { get; private set; }
    public string? FirstNameEn { get; private set; }
    public string? FatherNameEn { get; private set; }
    public string? GrandfatherNameEn { get; private set; }
    public string? FamilyNameEn { get; private set; }
    public Guid? NationalityId { get; private set; }
    public IdDocumentType? IdType { get; private set; }
    public DateOnly? IdIssueDate { get; private set; }
    public DateOnly? IdExpiryDate { get; private set; }
    public string? Employer { get; private set; }
    public Guid? EducationLevelId { get; private set; }
    public string? AlternatePhone { get; private set; }
    public string? HomePhone { get; private set; }
    public string? WorkPhone { get; private set; }
    public NationalAddress Address { get; private set; } = NationalAddress.Empty;

    /// <summary><see cref="IdentityUser{TKey}.PhoneNumber"/> in E.164, unique when set: a parent signs in with it
    /// (students plan F2).</summary>
    public string? NormalizedPhone { get; private set; }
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

    /// <summary>The account was made for a guardian of a student, and not on the Users page. It says how the account came to be and never changes, also
    /// when no student is left to whom it leads, or when the guardian comes to work here.</summary>
    public bool MadeForGuardian { get; private set; }

    public static ApplicationUser Create(string email, string fullName, Guid? createdBy, DateTimeOffset now, bool madeForGuardian = false)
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
            MadeForGuardian = madeForGuardian,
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

    /// <summary>Marks a deactivation made by the system, not by a person: the Parent role was removed because none of
    /// the user's children is current (students plan R1). Only such a deactivation is undone when a child becomes
    /// current again (review fix M1).</summary>
    public static readonly Guid SystemActor = new("00000000-0000-0000-0000-00000000a001");

    public bool DeactivatedBySystem => !IsActive && DeactivatedBy == SystemActor;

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
        SetPhone(phoneNumber);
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

    /// <summary>The primary phone: stored as typed, and in E.164 for sign-in and uniqueness.</summary>
    public void SetPhone(string? phoneNumber)
    {
        // Stored in E.164 when it is a valid number (students plan F2: the phone is a sign-in name), else as typed.
        NormalizedPhone = PhoneNumbers.Normalize(phoneNumber);
        PhoneNumber = NormalizedPhone ?? (string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim());
    }

    /// <summary>The contact details a user edits themselves (students plan S7): extra phones and the address.</summary>
    public void SetContact(string? alternatePhone, string? homePhone, string? workPhone, NationalAddress? address)
    {
        AlternatePhone = Clean(alternatePhone);
        HomePhone = Clean(homePhone);
        WorkPhone = Clean(workPhone);
        Address = (address ?? NationalAddress.Empty).Clean();
    }

    /// <summary>Sets the person fields. When the four-part names are given, the display names follow them.</summary>
    public void SetPerson(PersonDetails p)
    {
        FirstNameAr = Clean(p.FirstNameAr);
        FatherNameAr = Clean(p.FatherNameAr);
        GrandfatherNameAr = Clean(p.GrandfatherNameAr);
        FamilyNameAr = Clean(p.FamilyNameAr);
        FirstNameEn = Clean(p.FirstNameEn);
        FatherNameEn = Clean(p.FatherNameEn);
        GrandfatherNameEn = Clean(p.GrandfatherNameEn);
        FamilyNameEn = Clean(p.FamilyNameEn);
        NationalityId = p.NationalityId;
        IdType = p.IdType;
        IdIssueDate = p.IdIssueDate;
        IdExpiryDate = p.IdExpiryDate;
        Employer = Clean(p.Employer);
        EducationLevelId = p.EducationLevelId;
        AlternatePhone = Clean(p.AlternatePhone);
        HomePhone = Clean(p.HomePhone);
        WorkPhone = Clean(p.WorkPhone);
        Address = (p.Address ?? NationalAddress.Empty).Clean();
        if (JoinName(FirstNameAr, FatherNameAr, GrandfatherNameAr, FamilyNameAr) is { } ar)
        {
            FullName = ar;
        }

        if (JoinName(FirstNameEn, FatherNameEn, GrandfatherNameEn, FamilyNameEn) is { } en)
        {
            FullNameEn = en;
        }
    }

    /// <summary>The parts that are set, joined by spaces, or null when the first name is missing.</summary>
    public static string? JoinName(params string?[] parts) =>
        string.IsNullOrWhiteSpace(parts[0]) ? null : string.Join(' ', parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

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
