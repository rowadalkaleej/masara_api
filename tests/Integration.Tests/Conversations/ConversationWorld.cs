using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>
/// The people the conversation tests need, around one student (Salem) in Riyadh. Guardians: Khaled (father) and Hind
/// (aunt) with access, and Maryam (mother) without; Maryam has access to another child, so she can sign in. Huda,
/// Omar and the demo user Hessa are Supervisors in Riyadh, Reem in Jeddah, Layla is the Head Supervisor and Sara manages Riyadh,
/// where Nora is the Academic Coordinator. Ahmed is the Organization Administrator. Each person signs in the first time
/// a test asks for them. All values are made up.
/// </summary>
internal sealed class ConversationWorld : IDisposable
{
    public const string Supervisor = "branch_special_education_supervisor";
    public const string HeadSupervisor = "special_education_supervisor";
    public const string BranchManager = "branch_manager";
    public const string AcademicCoordinator = "academic_coordinator";
    public const string KhaledPhoneEnd = "01";
    public const string HindPhoneEnd = "02";
    public const string MaryamPhoneEnd = "03";

    private const string Password = "Fresh#2026-pass";
    private const string Identity = "/api/v1/identity";
    private const string Students = "/api/v1/students";

    private readonly ApiFactory factory;
    private readonly Dictionary<string, HttpClient> signedIn = [];
    private readonly Dictionary<string, (string Password, Guid? BranchId)> staff = [];

    private ConversationWorld(ApiFactory factory, Guid riyadh, Guid jeddah)
    {
        this.factory = factory;
        Riyadh = riyadh;
        Jeddah = jeddah;
    }

    public Guid Riyadh { get; }

    public Guid Jeddah { get; }

    /// <summary>Salem, a student in Riyadh.</summary>
    public Guid Student { get; private set; }

    /// <summary>Maryam's other child, in Riyadh: neither Khaled nor Hind is a guardian.</summary>
    public Guid OtherStudent { get; private set; }

    public Guid KhaledId { get; private set; }

    public Guid HindId { get; private set; }

    public Guid HudaId { get; private set; }

    public Guid OmarId { get; private set; }

    public Guid CareTeamMemberId { get; private set; }

    public static async Task<ConversationWorld> CreateAsync(ApiFactory factory, Guid riyadh, Guid jeddah)
    {
        ConversationWorld w = new(factory, riyadh, jeddah);
        HttpClient ahmed = await w.AhmedAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);

        w.Student = (await StudentFileTests.RegisterAsync(ahmed, riyadh, StudentFileTests.Student(saudi, "1800000001"))).GetProperty("id").GetGuid();
        w.KhaledId = await AddGuardianAsync(ahmed, w.Student, FamilyTests.Father("1000000601", "0505550601", "khaled@parents.test"), "Father", hasAccess: true);
        w.HindId = await AddGuardianAsync(ahmed, w.Student, Woman("هند", "1000000602", "0505550602", "hind@parents.test"), "Aunt", hasAccess: true);
        Guid maryam = await AddGuardianAsync(ahmed, w.Student, Woman("مريم", "1000000603", "0505550603", "maryam@parents.test"), "Mother", hasAccess: false);

        w.OtherStudent = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, riyadh, saudi, "1800000002", "فهد")).GetProperty("id").GetGuid();
        await FamilyTests.AddGuardianAsync(ahmed, w.OtherStudent, new { userId = maryam, link = new { relation = "Mother", hasAccess = true } });

        w.HudaId = await w.AddStaffAsync("huda", Supervisor, riyadh);
        w.OmarId = await w.AddStaffAsync("omar", Supervisor, riyadh);
        await w.AddStaffAsync("reem", Supervisor, jeddah);
        await w.AddStaffAsync("layla", HeadSupervisor);
        await w.AddStaffAsync("nora", AcademicCoordinator, riyadh);
        // Works with the student, and is on the care team in the tests that put them there (JoinCareTeamAsync).
        w.CareTeamMemberId = await w.AddStaffAsync("care-team-member", "teacher", riyadh);
        return w;
    }

    public Task<HttpClient> KhaledAsync() => GuardianAsync("0505550601", KhaledPhoneEnd);

    public Task<HttpClient> HindAsync() => GuardianAsync("0505550602", HindPhoneEnd);

    /// <summary>A guardian of <see cref="Student"/> without access.</summary>
    public Task<HttpClient> MaryamAsync() => GuardianAsync("0505550603", MaryamPhoneEnd);

    public Task<HttpClient> HudaAsync() => StaffAsync("huda");

    public Task<HttpClient> OmarAsync() => StaffAsync("omar");

    /// <summary>The demo Supervisor of Riyadh, there in every test.</summary>
    public Task<HttpClient> HessaAsync() =>
        OnceAsync("hessa", () => factory.SignInAsync(ApiFactory.Hessa, ApiFactory.DemoPassword, Riyadh));

    /// <summary>A Supervisor in Jeddah, not in the student's branch.</summary>
    public Task<HttpClient> ReemAsync() => StaffAsync("reem");

    /// <summary>The Head Supervisor.</summary>
    public Task<HttpClient> LaylaAsync() => StaffAsync("layla");

    /// <summary>The Academic Coordinator of Riyadh.</summary>
    public Task<HttpClient> NoraAsync() => StaffAsync("nora");

    public Task<HttpClient> CareTeamMemberAsync() => StaffAsync("care-team-member");

    /// <summary>The Head Supervisor puts them on the student's care team.</summary>
    public async Task JoinCareTeamAsync(Guid student, Guid userId) =>
        await SchoolWorld.SendAsync(await LaylaAsync(), HttpMethod.Post, $"/api/v1/diagnosis/students/{student}/care-team", new { userId }, HttpStatusCode.Created);

    public async Task LeaveCareTeamAsync(Guid student, Guid userId) =>
        await SchoolWorld.SendAsync(await LaylaAsync(), HttpMethod.Post, $"/api/v1/diagnosis/students/{student}/care-team/{userId}/remove", null, HttpStatusCode.OK);

    /// <summary>The Branch Manager of Riyadh.</summary>
    public Task<HttpClient> SaraAsync() =>
        OnceAsync("sara", () => factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, Riyadh));

    /// <summary>The Branch Manager of Jeddah, not the student's branch.</summary>
    public Task<HttpClient> ManalAsync() => AddedStaffAsync("manal", BranchManager);

    /// <summary>The Academic Coordinator of Jeddah, not the student's branch.</summary>
    public Task<HttpClient> YaraAsync() => AddedStaffAsync("yara", AcademicCoordinator);

    // Made only for the tests that ask for them.
    private Task<HttpClient> AddedStaffAsync(string name, string roleKey) => OnceAsync($"{name} added", async () =>
    {
        await AddStaffAsync(name, roleKey, Jeddah);
        return await StaffAsync(name);
    });

    /// <summary>The Organization Administrator.</summary>
    public Task<HttpClient> AhmedAsync() =>
        OnceAsync("ahmed", () => factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword));

    public Task<HttpClient> PlatformAdministratorAsync() => OnceAsync("admin", factory.SignInAsAdminAsync);

    /// <summary>Creates a staff user with the role in each of the branches (none: organization-wide). The first branch
    /// is the one they work in once signed in with <see cref="StaffAsync"/>. A Supervisor works at once.</summary>
    public async Task<Guid> AddStaffAsync(string name, string roleKey, params Guid[] branches)
    {
        Guid roleId = await factory.RoleIdAsync(roleKey);
        Guid?[] scopes = branches.Length == 0 ? [null] : [.. branches.Select(b => (Guid?)b)];
        JsonElement created = await SchoolWorld.SendAsync(await AhmedAsync(), HttpMethod.Post, $"{Identity}/users", new
        {
            fullName = name,
            email = $"{name}@masara.test",
            assignments = scopes.Select(branchId => new { roleId, branchId }).ToArray(),
            sendInvitation = false,
        }, HttpStatusCode.Created);
        staff[name] = (created.GetProperty("temporaryPassword").GetString()!, scopes[0]);
        Guid userId = created.GetProperty("user").GetProperty("id").GetGuid();
        await factory.ApproveWaitingAsync(userId);
        return userId;
    }

    /// <summary>Registers a student in Jeddah whom Khaled is a guardian of, with access.</summary>
    public async Task<Guid> AddKhaledsNephewInJeddahAsync()
    {
        HttpClient ahmed = await AhmedAsync();
        Guid nephew = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Jeddah, await StudentFileTests.SaudiAsync(ahmed), "1800000003")).GetProperty("id").GetGuid();
        await FamilyTests.AddGuardianAsync(ahmed, nephew, new { userId = KhaledId, link = new { relation = "Uncle", hasAccess = true } });
        return nephew;
    }

    /// <summary>Signs in a user made by <see cref="AddStaffAsync"/>, changing the temporary password first.</summary>
    public Task<HttpClient> StaffAsync(string name) => OnceAsync(name, async () =>
    {
        (string password, Guid? branchId) = staff[name];
        if (password != Password)
        {
            using HttpClient first = await factory.SignInAsync($"{name}@masara.test", password);
            HttpResponseMessage changed = await first.PostAsJsonAsync(TestApi.Url($"{Identity}/auth/change-password"),
                new { currentPassword = password, newPassword = Password });
            Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());
            staff[name] = (Password, branchId);
        }

        return await factory.SignInAsync($"{name}@masara.test", Password, branchId);
    });

    /// <summary>Moves the clock on. Every session has ended by then, so each person signs in again when next asked for.</summary>
    public void MoveOn(TimeSpan by)
    {
        Dispose();
        signedIn.Clear();
        factory.Console.Clear();
        factory.Clock.Advance(by);
    }

    /// <summary>Moves the clock on to the next time it is this hour of this day in Riyadh (see <see cref="MoveOn"/>).</summary>
    public void MoveTo(DayOfWeek day, int hour)
    {
        DateTimeOffset now = factory.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(3));
        DateTimeOffset then = new(now.Date.AddDays(day - now.DayOfWeek).AddHours(hour), now.Offset);
        MoveOn((then > now ? then : then.AddDays(7)) - now);
    }

    public void Dispose()
    {
        foreach (HttpClient client in signedIn.Values)
        {
            client.Dispose();
        }
    }

    private static object Woman(string firstNameAr, string nationalId, string phone, string email) => new
    {
        email,
        phone,
        gender = "Female",
        nationalId,
        person = new { firstNameAr, familyNameAr = "التجريبي" },
    };

    private static async Task<Guid> AddGuardianAsync(HttpClient client, Guid student, object parent, string relation, bool hasAccess) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Students}/{student}/parents",
            new { parent, link = new { relation, hasAccess } }, HttpStatusCode.Created)).GetProperty("userId").GetGuid();

    /// <summary>Guardians sign in with a code sent to their phone.</summary>
    private Task<HttpClient> GuardianAsync(string phone, string phoneEnd) => OnceAsync(phone, async () =>
    {
        HttpClient client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(TestApi.Url($"{Identity}/auth/login/phone/code"), new { phone })).StatusCode);
        string code = await factory.Console.WaitForCodeAsync(phoneEnd);
        JsonElement session = await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Identity}/auth/login/phone/verify", new { phone, code }, HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        return client;
    });

    private async Task<HttpClient> OnceAsync(string person, Func<Task<HttpClient>> signIn)
    {
        if (!signedIn.TryGetValue(person, out HttpClient? client))
        {
            client = await signIn();
            signedIn[person] = client;
        }

        return client;
    }
}
