using Identity.Domain.Users;

namespace Identity.UnitTests;

public class ApplicationUserTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_NormalizesTheEmail_AndUsesItAsUserName()
    {
        var user = ApplicationUser.Create("  Sara@Rais.SA ", "Sara Ahmed", null, Now);

        Assert.Equal("Sara@Rais.SA", user.Email);
        Assert.Equal("SARA@RAIS.SA", user.NormalizedEmail);
        Assert.Equal(user.NormalizedEmail, user.NormalizedUserName);
        Assert.True(user.IsActive);
        Assert.True(user.LockoutEnabled);
        Assert.False(string.IsNullOrEmpty(user.SecurityStamp));
    }

    [Fact]
    public void FailedSignIns_LockTheAccount_OnTheConfiguredAttempt()
    {
        var user = ApplicationUser.Create("a@b.c", "A", null, Now);

        for (int attempt = 1; attempt < 5; attempt++)
        {
            Assert.False(user.RegisterFailedSignIn(5, TimeSpan.FromMinutes(15), Now));
        }

        Assert.True(user.RegisterFailedSignIn(5, TimeSpan.FromMinutes(15), Now));
        Assert.True(user.IsLockedOutAt(Now + TimeSpan.FromMinutes(14)));
        Assert.False(user.IsLockedOutAt(Now + TimeSpan.FromMinutes(15)));
        Assert.Equal(0, user.AccessFailedCount);
    }

    [Fact]
    public void SuccessfulSignIn_ResetsTheCounter()
    {
        var user = ApplicationUser.Create("a@b.c", "A", null, Now);
        user.RegisterFailedSignIn(5, TimeSpan.FromMinutes(15), Now);

        user.RegisterSuccessfulSignIn(Now);

        Assert.Equal(0, user.AccessFailedCount);
        Assert.Equal(Now, user.LastSignInAt);
    }

    [Fact]
    public void DeactivateAndActivate_ChangeTheAccessStamp()
    {
        var user = ApplicationUser.Create("a@b.c", "A", null, Now);
        Guid before = user.AccessStamp;
        var admin = Guid.CreateVersion7();

        user.Deactivate(admin, Now);
        Guid afterDeactivate = user.AccessStamp;
        user.Activate();

        Assert.NotEqual(before, afterDeactivate);
        Assert.NotEqual(afterDeactivate, user.AccessStamp);
        Assert.True(user.IsActive);
        Assert.Null(user.DeactivatedAt);
    }
}
