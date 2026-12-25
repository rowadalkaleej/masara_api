using System.Net;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Identity;

/// <summary>Hessa, the demo Supervisor of Riyadh: with her, someone can open the branch scheduling settings by hand.</summary>
public sealed class DemoUsersTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Hessa_ReadsTheSchedulingSettingsOfRiyadh_AndNotOfJeddah()
    {
        using HttpClient hessa = await Factory.SignInAsync(ApiFactory.Hessa, ApiFactory.DemoPassword, Riyadh);

        foreach (Func<Guid, string> read in new Func<Guid, string>[] { SchoolWorld.CalendarSettings, SchoolWorld.Rooms, SchoolWorld.Absences })
        {
            await SchoolWorld.SendAsync(hessa, HttpMethod.Get, read(Riyadh), null, HttpStatusCode.OK);
            await SchoolWorld.SendAsync(hessa, HttpMethod.Get, read(Jeddah), null, HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task SeedingAgain_LeavesOneHessa_WithOneRole()
    {
        await Factory.SeedAsync();

        Assert.Equal(1L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.users where \"NormalizedEmail\" = upper(@email)", ("email", ApiFactory.Hessa)));
        Assert.Equal(1L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.user_role_assignments where \"UserId\" = @user", ("user", await Factory.UserIdAsync(ApiFactory.Hessa))));
    }
}
