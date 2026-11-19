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

    // EF Core.
    private ApplicationUser()
    {
    }

    public string FullName { get; private set; } = string.Empty;
    public string? ProfileImageKey { get; private set; }
    public string? PreferredLanguage { get; private set; }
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

    private static string NewStamp() => Guid.NewGuid().ToString("N");
}
