namespace Identity.Domain.Users;

internal enum PasswordTokenPurpose
{
    Reset,
    Invite,
}

/// <summary>
/// A single-use link to set a password: an invitation (72 h) or a reset (30 min). Only the SHA-256 hash of
/// the token is stored. Issuing a new token of the same purpose spends the user's earlier unused ones.
/// </summary>
internal sealed class PasswordResetToken
{
    public static readonly TimeSpan InviteLifetime = TimeSpan.FromHours(72);
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(30);

    // EF Core.
    private PasswordResetToken()
    {
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public PasswordTokenPurpose Purpose { get; private set; }
    public byte[] TokenHash { get; private set; } = [];
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? UsedAt { get; private set; }
    public Guid? IssuedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static PasswordResetToken Issue(Guid userId, PasswordTokenPurpose purpose, byte[] tokenHash, Guid? issuedBy, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        Purpose = purpose,
        TokenHash = tokenHash,
        ExpiresAt = now + (purpose == PasswordTokenPurpose.Invite ? InviteLifetime : ResetLifetime),
        IssuedBy = issuedBy,
        CreatedAt = now,
    };

    public bool IsUsableAt(DateTimeOffset now) => UsedAt is null && ExpiresAt > now;

    public void MarkUsed(DateTimeOffset now) => UsedAt ??= now;
}
