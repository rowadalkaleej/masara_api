namespace Identity.Domain.Sessions;

/// <summary>
/// One sign-in on one device (BR-IAM-002). Its id is the access token's <c>sid</c>. The refresh token is
/// stored only as a SHA-256 hash and rotates on every refresh; the hash just rotated out is kept so that
/// presenting it again (a stolen, replayed token) can be detected. A session expires when it is idle
/// longer than the idle timeout (counted from the last thing the user did, not from a refresh) or older than the absolute timeout, whichever is first.
/// </summary>
internal sealed class UserSession
{
    public const int UserAgentMaxLength = 512;

    // EF Core.
    private UserSession()
    {
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }

    /// <summary>The same for every rotation of one sign-in.</summary>
    public Guid FamilyId { get; private set; }

    public byte[] RefreshTokenHash { get; private set; } = [];
    public byte[]? PreviousTokenHash { get; private set; }

    /// <summary>The user's security stamp when the session started; a later change ends the session.</summary>
    public string SecurityStamp { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastSeenAt { get; private set; }

    /// <summary>When the user last did something, as far as the client told.</summary>
    public DateTimeOffset LastActivityAt { get; private set; }

    public DateTimeOffset IdleExpiresAt { get; private set; }
    public DateTimeOffset AbsoluteExpiresAt { get; private set; }
    public System.Net.IPAddress? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? RevokedBy { get; private set; }
    public SessionRevokeReason? RevokeReason { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public static UserSession Start(
        Guid userId,
        string securityStamp,
        byte[] refreshTokenHash,
        DateTimeOffset now,
        TimeSpan idleTimeout,
        TimeSpan absoluteTimeout,
        System.Net.IPAddress? ipAddress,
        string? userAgent)
    {
        DateTimeOffset absoluteExpiresAt = now + absoluteTimeout;
        var id = Guid.CreateVersion7();
        return new UserSession
        {
            Id = id,
            UserId = userId,
            FamilyId = id,
            RefreshTokenHash = refreshTokenHash,
            SecurityStamp = securityStamp,
            CreatedAt = now,
            LastSeenAt = now,
            LastActivityAt = now,
            IdleExpiresAt = Min(now + idleTimeout, absoluteExpiresAt),
            AbsoluteExpiresAt = absoluteExpiresAt,
            IpAddress = ipAddress,
            UserAgent = Truncate(userAgent),
        };
    }

    /// <summary>Usable at <paramref name="now"/>: not revoked, not idle too long, not too old.</summary>
    public bool IsActiveAt(DateTimeOffset now) =>
        !IsRevoked && now < IdleExpiresAt && now < AbsoluteExpiresAt;

    /// <summary>
    /// Replaces the refresh token. The idle expiry is counted from the last activity, never past the absolute expiry: a
    /// refresh alone does not move it. With a shorter <paramref name="idleTimeout"/> than before the session may be over now.
    /// </summary>
    /// <param name="idleFor">How long ago the user last did something; null when the client does not say.</param>
    public void Rotate(byte[] newRefreshTokenHash, DateTimeOffset now, TimeSpan idleTimeout, TimeSpan? idleFor)
    {
        if (!IsActiveAt(now))
        {
            throw new InvalidOperationException("An inactive session cannot be rotated.");
        }

        PreviousTokenHash = RefreshTokenHash;
        RefreshTokenHash = newRefreshTokenHash;
        LastSeenAt = now;

        // Never back: another tab may have told of something later. Never ahead of now either.
        if (idleFor is { } ago && now - Max(ago, TimeSpan.Zero) is var activity && activity > LastActivityAt)
        {
            LastActivityAt = activity;
        }

        IdleExpiresAt = Min(LastActivityAt + idleTimeout, AbsoluteExpiresAt);
    }

    /// <summary>Ends the session. A second revoke keeps the first reason.</summary>
    public void Revoke(Guid? by, SessionRevokeReason reason, DateTimeOffset now)
    {
        if (IsRevoked)
        {
            return;
        }

        RevokedAt = now;
        RevokedBy = by;
        RevokeReason = reason;
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static string? Truncate(string? userAgent) =>
        userAgent is { Length: > UserAgentMaxLength } ? userAgent[..UserAgentMaxLength] : userAgent;

    /// <summary>The user changed their own password in this session: it survives the new security stamp.</summary>
    public void AdoptSecurityStamp(string securityStamp) => SecurityStamp = securityStamp;
}
