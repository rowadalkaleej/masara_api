using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 78: who reads the IEPs of a student, who may change them, and what the page says of the care
/// team.</summary>
public sealed class IepAccessTests(ApiFactory factory) : IepTestBase(factory)
{
    [Fact]
    public async Task TheSupervisorAndTheHeadSupervisorMayChangeIt_TheOtherReadersOnlyRead()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        Guid iep = Id(await DraftAsync(w));

        foreach (HttpClient supervisor in new[] { w.Huda, w.Layla })
        {
            await AssertReadsAsync(supervisor, w.Student, iep, mayChange: true);
        }

        // The care team member, the Branch Manager, the Academic Coordinator and the Organization Administrator.
        foreach (HttpClient reader in new[] { w.Mohamed, sara, coordinator, w.Ahmed })
        {
            await AssertReadsAsync(reader, w.Student, iep, mayChange: false);
        }
    }

    [Fact]
    public async Task ForEveryoneElse_TheIepDoesNotExist()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", Teacher, Riyadh);
        using HttpClient specialist = await StaffAsync(w.Ahmed, "specialist", Specialist, Riyadh);
        using HttpClient managerElsewhere = await StaffAsync(w.Ahmed, "manager", BranchManager, Jeddah);
        using HttpClient admin = await AdminAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid iep = Id(await DraftAsync(w));

        foreach (HttpClient outsider in new[] { w.Omar, teacher, specialist, managerElsewhere, admin, guardian })
        {
            await AssertHiddenAsync(outsider, w.Student, iep);
        }

        await AssertHiddenAsync(w.Huda, Guid.CreateVersion7(), Guid.CreateVersion7());
        using HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url(IepUrl(iep)))).StatusCode);
    }

    [Fact]
    public async Task AMemberReadsWhileOnTheCareTeam_AndTheIepFollowsTheStudentToAnotherBranch()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid iep = Id(await DraftAsync(w));
        await AssertHiddenAsync(rami, w.Student, iep);

        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        await AssertReadsAsync(rami, w.Student, iep, mayChange: false);
        await RemoveMemberAsync(w.Huda, w.Student, ramiId);
        await AssertHiddenAsync(rami, w.Student, iep);

        await MoveToJeddahAsync(w.Ahmed, w.Student);

        await AssertReadsAsync(w.Omar, w.Student, iep, mayChange: true);
        foreach (HttpClient ofRiyadh in new[] { w.Huda, w.Mohamed })
        {
            await AssertHiddenAsync(ofRiyadh, w.Student, iep);
        }

        // Mohamed is still on the care team and responsible, and works in Riyadh and Dammam only.
        JsonElement member = Assert.Single((await GetAsync(w.Omar, IepUrl(iep))).GetProperty("careTeam").EnumerateArray());
        Assert.Equal((w.MohamedId, false), (Id(member.GetProperty("user")), Is(member, "hasAccess")));
    }

    [Fact]
    public async Task AFinishedIep_IsReadOnlyForEveryone_AndAnActiveOneKeepsItsTemplate()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid iep = Id(await DraftAsync(w));

        // No route changes the status yet.
        foreach ((string status, bool canEdit) in new[] { ("Active", true), ("Completed", false), ("Cancelled", false) })
        {
            await Factory.ExecuteAsync("update iep.ieps set \"Status\" = @status where \"Id\" = @id", ("status", status), ("id", iep));
            JsonElement read = await GetAsync(w.Huda, IepUrl(iep));
            Assert.Equal((status, canEdit, false), (Text(read, "status"), Is(read, "canEdit"), Is(read, "canSwitchTemplate")));
        }
    }

    [Fact]
    public async Task EveryRequiredSpecialization_ShowsWhetherACareTeamMemberCoversIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await RequireAsync(w, $"medical-diagnoses/{w.World.Catalog.Autism}", "SLP");
        await RequireAsync(w, $"medical-categories/{w.World.Catalog.Developmental}", "BEHAVIOUR");

        // Of the approved category, which no medical diagnosis has.
        await RequireAsync(w, $"medical-categories/{w.World.Catalog.Sensory}", "HEARING");
        Submitted s = await SubmitAsync(w);
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Sensory, s.Decisions)));
        await DrainOutboxAsync();
        JsonElement iep = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal([("BEHAVIOUR", false), ("HEARING", false), ("SLP", false)], Required(iep));
        Assert.True(Is(Assert.Single(iep.GetProperty("careTeam").EnumerateArray()), "isOutsideSpecialization"));

        Guid zaid = await CreateUserAsync(w.Ahmed, "zaid", Teacher, Riyadh);
        await SendAsync(w.Ahmed, HttpMethod.Put, $"/api/v1/education/branches/{Riyadh}/teachers/{zaid}/specialization",
            new { specializationIds = new[] { speech } }, HttpStatusCode.OK);
        await AddMemberAsync(w.Huda, w.Student, zaid);

        iep = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal([("BEHAVIOUR", false), ("HEARING", false), ("SLP", true)], Required(iep));
        JsonElement added = iep.GetProperty("careTeam").EnumerateArray().Single(m => Id(m.GetProperty("user")) == zaid);
        Assert.Equal((false, 0), (Is(added, "isOutsideSpecialization"), added.GetProperty("responsibleFor").GetInt32()));
        Assert.Equal(["BEHAVIOUR", "HEARING", "SLP"], (await GetAsync(w.Huda, TeamOf(w.Student))).GetProperty("requiredSpecializations").EnumerateArray()
            .Select(r => Text(r.GetProperty("specialization"), "code")));
    }

    private static async Task AssertReadsAsync(HttpClient client, Guid student, Guid iep, bool mayChange)
    {
        Assert.Equal(iep, Id(Assert.Single(await ListIepsAsync(client, student))));
        JsonElement read = await GetAsync(client, IepUrl(iep));
        Assert.Equal((mayChange, mayChange), (Is(read, "canEdit"), Is(read, "canSwitchTemplate")));
        Assert.Single(await ItemsAsync(client, $"{IepUrl(iep)}/history"));
    }

    private static async Task AssertHiddenAsync(HttpClient client, Guid student, Guid iep)
    {
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, client.GetAsync(TestApi.Url(IepsOf(student))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, client.GetAsync(TestApi.Url(IepUrl(iep))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, client.GetAsync(TestApi.Url($"{IepUrl(iep)}/history")));
    }

    private static async Task<Guid> RequireAsync(SectionWorld w, string medical, string code)
    {
        Guid id = await EntryAsync(w, "specializations", code);
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/{medical}/links/{id}", null, HttpStatusCode.OK);
        return id;
    }

    private static (string? Code, bool IsCovered)[] Required(JsonElement iep) =>
        [.. iep.GetProperty("requiredSpecializations").EnumerateArray().Select(r => (Text(r.GetProperty("specialization"), "code"), Is(r, "isCovered")))];
}
