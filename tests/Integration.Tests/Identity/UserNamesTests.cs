using System.Net;
using System.Text.Json;
using Integration.Tests.Erasure;
using Integration.Tests.Students;
using Students.Contracts.Erasure;

namespace Integration.Tests.Identity;

/// <summary>Naming users by their ids: a name for whom the caller finds in the list, and which accounts were erased. Of any other id the answer says nothing.</summary>
public sealed class UserNamesTests(ApiFactory factory) : ErasureTestBase(factory)
{
    private const string Users = "/api/v1/identity/users";
    private const string Names = $"{Users}/names";

    [Fact]
    public async Task ABranchManager_ReadsTheNamesOfTheirBranch_AndNothingAboutAnyOtherId()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid mine = await CreateUserAsync(ahmed, "huda", "teacher", Riyadh);
        Guid notMine = await CreateUserAsync(ahmed, "reem", "teacher", Dammam);
        var never = Guid.CreateVersion7();

        JsonElement answer = await NamesAsync(sara, mine, notMine, never);

        JsonElement name = Assert.Single(answer.GetProperty("names").EnumerateArray());
        Assert.Equal((mine, "huda"), (name.GetProperty("id").GetGuid(), name.GetProperty("fullName").GetString()));
        Assert.Empty(answer.GetProperty("gone").EnumerateArray());

        // Alone too, and to the letter.
        Assert.Equal("""{"names":[],"gone":[]}""", (await NamesAsync(sara, notMine)).GetRawText());
        Assert.Equal("""{"names":[],"gone":[]}""", (await NamesAsync(sara, never)).GetRawText());

        // Whoever may see every user gets the other name as well.
        Assert.Equal(2, (await NamesAsync(ahmed, mine, notMine, never)).GetProperty("names").GetArrayLength());
    }

    [Fact]
    public async Task AnErasedAccount_IsGone_ForWhoeverReadsUsers()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid child = await RegisterAsync(ahmed, "1700000601");
        Guid father = await GuardianOfAsync(child);
        Assert.Equal("""{"names":[],"gone":[]}""", (await NamesAsync(sara, father)).GetRawText());

        await SetStatusAsync(ahmed, child, "Withdrawn");
        await EraseAsync(child, ErasureParts.All);
        // The security events are pruned after a while.
        await Factory.ExecuteAsync("delete from identity.security_events");

        foreach (HttpClient reader in new[] { ahmed, sara })
        {
            JsonElement answer = await NamesAsync(reader, father, Guid.CreateVersion7());
            Assert.Empty(answer.GetProperty("names").EnumerateArray());
            Assert.Equal(father, Assert.Single(answer.GetProperty("gone").EnumerateArray()).GetGuid());
        }
    }

    /// <summary>They never held a role, so no other history than the security events, which are pruned, would remember the account.</summary>
    [Fact]
    public async Task TheErasedAccountOfAGuardianWithoutAccess_IsGone_AlsoWhenTheSecurityEventsArePruned()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid child = await RegisterAsync(ahmed, "1700000602");
        Guid mother = await MotherWithoutAccessAsync(ahmed, child, "602");
        await SetStatusAsync(ahmed, child, "Withdrawn");
        await EraseAsync(child, ErasureParts.All);
        await Factory.ExecuteAsync("delete from identity.security_events");

        Assert.Equal(mother, Assert.Single((await NamesAsync(ahmed, mother)).GetProperty("gone").EnumerateArray()).GetGuid());
    }

    [Fact]
    public async Task OfAnErasedAccount_TheIdAndTheTimeOfTheErasureAreKept_AndNothingElse()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid child = await RegisterAsync(ahmed, "1700000606");
        Guid father = await GuardianOfAsync(child);
        await SetStatusAsync(ahmed, child, "Withdrawn");
        Assert.Equal(0, await CountAsync("identity.erased_accounts"));

        StudentErased erased = await EraseAsync(child, ErasureParts.All);

        using var row = JsonDocument.Parse(await Factory.ScalarAsync<string>("select to_jsonb(e)::text from identity.erased_accounts e"));
        Assert.Equal(["ErasedAt", "Id"], row.RootElement.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(father, row.RootElement.GetProperty("Id").GetGuid());
        Assert.Equal(erased.ErasedAt, row.RootElement.GetProperty("ErasedAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
    }

    /// <summary>Those who were erased before the table was there: the role in the audit log tells it, and for who never had one the security events.</summary>
    [Fact]
    public async Task AnAccountErasedBeforeTheTableWasThere_IsGone()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid child = await RegisterAsync(ahmed, "1700000607");
        Guid father = await GuardianOfAsync(child);
        Guid mother = await MotherWithoutAccessAsync(ahmed, child, "607");
        await SetStatusAsync(ahmed, child, "Withdrawn");
        await EraseAsync(child, ErasureParts.All);
        await Factory.ExecuteAsync("delete from identity.erased_accounts");

        Assert.Equal(new HashSet<Guid> { father, mother }, await GoneAsync(ahmed, father, mother));

        await Factory.ExecuteAsync("delete from identity.security_events");
        Assert.Equal([father], await GoneAsync(ahmed, father, mother));
    }

    /// <summary>Whoever only appoints Supervisors finds the staff, also those without a role. A guardian without one is no staff.</summary>
    [Fact]
    public async Task AHeadSupervisor_FindsStaffWithoutARole_AndNoGuardianWithoutOne()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        Guid huda = await CreateUserAsync(ahmed, "huda", "teacher", Riyadh);
        await Factory.ExecuteAsync("delete from identity.user_role_assignments where \"UserId\" = @huda", ("huda", huda));
        Guid child = await RegisterAsync(ahmed, "1700000603");
        Guid father = await GuardianOfAsync(child);
        Guid mother = await MotherWithoutAccessAsync(ahmed, child, "603");

        Assert.Equal([huda], await NamedAsync(layla, huda, father, mother));
        Assert.Equal([huda], (await FoundAsync(layla)).Intersect([huda, father, mother]));
        await SchoolWorld.SendAsync(layla, HttpMethod.Get, $"{Users}/{huda}/access", null, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(layla, HttpMethod.Get, $"{Users}/{mother}/access", null, HttpStatusCode.NotFound);

        // The suspension of the only child takes the role of the father.
        await Suspending.SuspendAsync(ahmed, child);
        Assert.Equal(0, await CountAsync("identity.user_role_assignments where \"UserId\" = @father", ("father", father)));
        Assert.Equal([huda], await NamedAsync(layla, huda, father, mother));

        // Whoever views users still finds everybody.
        Assert.Equal(3, (await NamedAsync(ahmed, huda, father, mother)).Length);
        Assert.Equal(3, (await FoundAsync(ahmed)).Intersect([huda, father, mother]).Count());
    }

    /// <summary>The account of who waits is one of the staff, and whoever appointed them can withdraw it.</summary>
    [Fact]
    public async Task AHeadSupervisor_FindsAGuardianWithoutARole_WhoWaitsToBeSupervisor()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        Guid mother = await MotherWithoutAccessAsync(ahmed, await RegisterAsync(ahmed, "1700000604"), "604");
        HttpResponseMessage appointed = await AppointAsync(ahmed, mother, await Factory.RoleIdAsync("branch_special_education_supervisor"), Riyadh);
        Assert.True(appointed.IsSuccessStatusCode);

        Assert.Equal([mother], await NamedAsync(layla, mother));
    }

    [Fact]
    public async Task AHeadSupervisor_DoesNotFindAFormerGuardian()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        Guid child = await RegisterAsync(ahmed, "1700000605");
        Guid father = await GuardianOfAsync(child);
        await FamilyTests.AddGuardianAsync(ahmed, child, new
        {
            parent = new { email = "m605@parents.test", phone = "0502222605", nationalId = "2000000605", person = new { firstNameAr = "نورة", familyNameAr = "التجريبي" } },
            link = new { relation = "Mother", hasAccess = true, isPrimary = true },
        });
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Students}/{child}/parents/{father}", null, HttpStatusCode.NoContent);

        Assert.Empty(await NamedAsync(layla, father));
        Assert.Equal([father], await NamedAsync(ahmed, father));
    }

    /// <summary>Nobody deactivated the account, and no link says any more that it is of a guardian.</summary>
    [Fact]
    public async Task AHeadSupervisor_DoesNotFindAGuardianWithoutAccess_WhoWasTakenOffTheStudent()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        Guid child = await RegisterAsync(ahmed, "1700000608");
        Guid mother = await MotherWithoutAccessAsync(ahmed, child, "608");
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Students}/{child}/parents/{mother}", null, HttpStatusCode.NoContent);

        Assert.Empty(await NamedAsync(layla, mother));
        Assert.DoesNotContain(mother, await FoundAsync(layla));
        await SchoolWorld.SendAsync(layla, HttpMethod.Get, $"{Users}/{mother}/access", null, HttpStatusCode.NotFound);
        Assert.Equal([mother], await NamedAsync(ahmed, mother));
    }

    /// <summary>The account of one was made for a guardian, and that of the other for a teacher, who is found without a role too.</summary>
    [Fact]
    public async Task AHeadSupervisor_FindsWhoIsBothStaffAndAGuardian()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        Guid child = await RegisterAsync(ahmed, "1700000609");
        Guid mother = await MotherWithoutAccessAsync(ahmed, child, "609");
        Assert.True((await AssignAsync(ahmed, mother, await Factory.RoleIdAsync("teacher"), Riyadh)).IsSuccessStatusCode);
        Guid huda = await CreateUserAsync(ahmed, "huda", "teacher", Riyadh);
        await FamilyTests.AddGuardianAsync(ahmed, child, new { userId = huda, link = new { relation = "Mother", hasAccess = false } });

        Assert.Equal(new HashSet<Guid> { mother, huda }, [.. await NamedAsync(layla, mother, huda)]);
        Assert.Equal(2, (await FoundAsync(layla)).Intersect([mother, huda]).Count());

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Students}/{child}/parents/{huda}", null, HttpStatusCode.NoContent);
        await Factory.ExecuteAsync("delete from identity.user_role_assignments where \"UserId\" = @huda", ("huda", huda));
        Assert.Equal([huda], await NamedAsync(layla, huda));
    }

    /// <summary>Nothing but how her account came to be tells her from the staff: she is on no student any more, and nobody deactivated her.</summary>
    [Fact]
    public async Task AHeadSupervisor_DoesNotFindAFormerGuardian_WhoNoLongerWorksHere()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        Guid child = await RegisterAsync(ahmed, "1700000610");
        Guid mother = await MotherWithoutAccessAsync(ahmed, child, "610");
        Assert.True((await AssignAsync(ahmed, mother, await Factory.RoleIdAsync("teacher"), Riyadh)).IsSuccessStatusCode);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Students}/{child}/parents/{mother}", null, HttpStatusCode.NoContent);
        Assert.Equal([mother], await NamedAsync(layla, mother));

        Guid role = await Factory.ScalarAsync<Guid>("select \"Id\" from identity.user_role_assignments where \"UserId\" = @mother", ("mother", mother));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Users}/{mother}/access/{role}", null, HttpStatusCode.NoContent);

        Assert.Empty(await NamedAsync(layla, mother));
        Assert.DoesNotContain(mother, await FoundAsync(layla));
        await SchoolWorld.SendAsync(layla, HttpMethod.Get, $"{Users}/{mother}/access", null, HttpStatusCode.NotFound);
        Assert.Equal([mother], await NamedAsync(ahmed, mother));
        Assert.Contains(mother, await FoundAsync(ahmed));
    }

    [Fact]
    public async Task ItNeedsThePermissionOfTheList_AndTakes100IdsAtMost()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient teacher = await StaffAsync(ahmed, "huda", "teacher", Riyadh);
        await SchoolWorld.SendAsync(teacher, HttpMethod.Get, $"{Names}?ids={Guid.NewGuid()}", null, HttpStatusCode.Forbidden);

        Assert.Equal("""{"names":[],"gone":[]}""", (await NamesAsync(ahmed)).GetRawText());
        Guid[] ids = [.. Enumerable.Range(0, 101).Select(_ => Guid.NewGuid())];
        JsonElement refused = await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, TestApi.WithIds(Names, ids), null, HttpStatusCode.BadRequest);
        Assert.Equal("ids", Assert.Single(refused.GetProperty("errors").EnumerateArray()).GetProperty("field").GetString());
    }

    private static Task<JsonElement> NamesAsync(HttpClient client, params Guid[] ids) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, TestApi.WithIds(Names, ids), null, HttpStatusCode.OK);

    private static async Task<HashSet<Guid>> GoneAsync(HttpClient client, params Guid[] ids) =>
        [.. (await NamesAsync(client, ids)).GetProperty("gone").EnumerateArray().Select(id => id.GetGuid())];

    private static async Task<Guid[]> NamedAsync(HttpClient client, params Guid[] ids) =>
        [.. (await NamesAsync(client, ids)).GetProperty("names").EnumerateArray().Select(n => n.GetProperty("id").GetGuid())];

    private static async Task<Guid[]> FoundAsync(HttpClient client) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Users}?pageSize=100", null, HttpStatusCode.OK))
            .GetProperty("items").EnumerateArray().Select(u => u.GetProperty("id").GetGuid())];

    private static async Task<Guid> MotherWithoutAccessAsync(HttpClient client, Guid child, string number) =>
        (await FamilyTests.AddGuardianAsync(client, child, new
        {
            parent = new { email = $"m{number}@parents.test", phone = $"0502222{number}", nationalId = $"2000000{number}", person = new { firstNameAr = "نورة", familyNameAr = "التجريبي" } },
            link = new { relation = "Mother", hasAccess = false },
        })).GetProperty("userId").GetGuid();

    private Task<Guid> GuardianOfAsync(Guid student) =>
        Factory.ScalarAsync<Guid>("select \"UserId\" from students.student_guardians where \"StudentId\" = @id", ("id", student));
}
