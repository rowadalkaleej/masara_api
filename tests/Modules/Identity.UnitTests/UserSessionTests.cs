using Identity.Domain.Sessions;

namespace Identity.UnitTests;

public class UserSessionTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan Absolute = TimeSpan.FromHours(12);

    private static UserSession NewSession() =>
        UserSession.Start(Guid.CreateVersion7(), "stamp", [1, 2, 3], Start, Idle, Absolute, null, "agent");

    [Fact]
    public void Start_UsesItsOwnIdAsTheFamily_AndSetsBothExpiries()
    {
        UserSession session = NewSession();

        Assert.Equal(session.Id, session.FamilyId);
        Assert.Equal(Start + Idle, session.IdleExpiresAt);
        Assert.Equal(Start + Absolute, session.AbsoluteExpiresAt);
        Assert.True(session.IsActiveAt(Start));
    }

    [Fact]
    public void IdleTimeout_EndsTheSession_WhenNotRefreshed()
    {
        UserSession session = NewSession();

        Assert.True(session.IsActiveAt(Start + Idle - TimeSpan.FromSeconds(1)));
        Assert.False(session.IsActiveAt(Start + Idle));
    }

    [Fact]
    public void Rotate_CountsTheIdleExpiryFromTheActivity_AndKeepsThePreviousHash()
    {
        UserSession session = NewSession();
        DateTimeOffset later = Start + TimeSpan.FromMinutes(50);

        session.Rotate([9, 9], later, Idle, idleFor: TimeSpan.FromMinutes(20));

        Assert.Equal(Start + TimeSpan.FromMinutes(30) + Idle, session.IdleExpiresAt);
        Assert.Equal([9, 9], session.RefreshTokenHash);
        Assert.Equal([1, 2, 3], session.PreviousTokenHash);
        Assert.Equal(later, session.LastSeenAt);
    }

    [Fact]
    public void Rotate_WithoutActivity_LeavesTheIdleExpiry()
    {
        UserSession session = NewSession();

        session.Rotate([9], Start + TimeSpan.FromMinutes(50), Idle, idleFor: null);
        session.Rotate([8], Start + TimeSpan.FromMinutes(55), Idle, idleFor: TimeSpan.FromMinutes(55));

        Assert.Equal(Start + Idle, session.IdleExpiresAt);
    }

    [Fact]
    public void Rotate_ByATabThatKnowsOfLessActivity_DoesNotMoveTheIdleExpiryBack()
    {
        UserSession session = NewSession();
        DateTimeOffset later = Start + TimeSpan.FromMinutes(50);

        session.Rotate([9], later, Idle, idleFor: TimeSpan.Zero);
        session.Rotate([8], later, Idle, idleFor: TimeSpan.FromMinutes(40));

        Assert.Equal(later + Idle, session.IdleExpiresAt);
    }

    [Fact]
    public void Rotate_WithActivityInTheFuture_CountsItAsNow()
    {
        UserSession session = NewSession();

        session.Rotate([9], Start, Idle, idleFor: TimeSpan.FromHours(-5));

        Assert.Equal(Start + Idle, session.IdleExpiresAt);
    }

    [Fact]
    public void Rotate_FollowsAShorterIdleTimeout()
    {
        UserSession session = NewSession();
        DateTimeOffset later = Start + TimeSpan.FromMinutes(20);

        session.Rotate([9], later, TimeSpan.FromMinutes(10), idleFor: null);

        Assert.False(session.IsActiveAt(later));
    }

    [Fact]
    public void AbsoluteTimeout_CapsTheSlidingIdleExpiry()
    {
        UserSession session = NewSession();
        DateTimeOffset nearEnd = Start + Absolute - TimeSpan.FromMinutes(10);

        // Keep it busy until near the end: refresh every 50 minutes.
        for (DateTimeOffset t = Start + TimeSpan.FromMinutes(50); t <= nearEnd; t += TimeSpan.FromMinutes(50))
        {
            session.Rotate([(byte)t.Minute], t, Idle, idleFor: TimeSpan.Zero);
        }

        Assert.Equal(session.AbsoluteExpiresAt, session.IdleExpiresAt);
        Assert.False(session.IsActiveAt(Start + Absolute));
    }

    [Fact]
    public void Revoke_EndsTheSession_AndKeepsTheFirstReason()
    {
        UserSession session = NewSession();
        var by = Guid.CreateVersion7();

        session.Revoke(by, SessionRevokeReason.SignOut, Start);
        session.Revoke(null, SessionRevokeReason.ByAdmin, Start + TimeSpan.FromMinutes(1));

        Assert.False(session.IsActiveAt(Start));
        Assert.Equal(SessionRevokeReason.SignOut, session.RevokeReason);
        Assert.Equal(by, session.RevokedBy);
        Assert.Throws<InvalidOperationException>(() => session.Rotate([7], Start, Idle, idleFor: null));
    }

    [Fact]
    public void Start_TruncatesLongUserAgents()
    {
        var session = UserSession.Start(
            Guid.CreateVersion7(), "s", [1], Start, Idle, Absolute, null, new string('x', 2000));

        Assert.Equal(UserSession.UserAgentMaxLength, session.UserAgent!.Length);
    }
}
