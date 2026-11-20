using Organization.Domain.Branches;

namespace Organization.UnitTests;

public class BranchTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("RUH", true)]
    [InlineData(" mkk-2 ", true)]
    [InlineData("AB", true)]
    [InlineData("A", false)]
    [InlineData("TOO-LONG-CODE-123456X", false)]
    [InlineData("RU H", false)]
    [InlineData("جدة", false)]
    public void Code_FollowsTheD5Rule(string code, bool valid) => Assert.Equal(valid, Branch.IsValidCode(code));

    [Fact]
    public void Create_StoresTheCodeUpperCased_AndRefusesAnInvalidOne()
    {
        var branch = Branch.Create(Guid.NewGuid(), " mkk-2 ", "فرع مكة", "Makkah", "Makkah", Now);

        Assert.Equal("MKK-2", branch.Code);
        Assert.Throws<ArgumentException>(() => Branch.Create(Guid.NewGuid(), "a b", "x", "x", "x", Now));
    }

    [Fact]
    public void DeactivateAndActivate_AreIdempotent_AndKeepWhoDeactivated()
    {
        var branch = Branch.Create(Guid.NewGuid(), "JED", "فرع جدة", "Jeddah", "Jeddah", Now);
        var admin = Guid.NewGuid();

        Assert.True(branch.Deactivate(admin, Now));
        Assert.False(branch.Deactivate(Guid.NewGuid(), Now.AddHours(1)));
        Assert.Equal(admin, branch.DeactivatedBy);
        Assert.Equal(Now, branch.DeactivatedAt);

        Assert.True(branch.Activate());
        Assert.False(branch.Activate());
        Assert.Null(branch.DeactivatedAt);
    }

    [Fact]
    public void Update_TrimsAndClearsBlankContactFields()
    {
        var branch = Branch.Create(Guid.NewGuid(), "DMM", "فرع الدمام", "Dammam", "Dammam", Now);

        branch.Update(" فرع ", " Dammam East ", " Khobar ", "  ", " 0130000000 ", null);

        Assert.Equal("Dammam East", branch.NameEn);
        Assert.Equal("Khobar", branch.City);
        Assert.Null(branch.Email);
        Assert.Equal("0130000000", branch.PhoneNumber);
        Assert.Equal("DMM", branch.Code);
    }
}
