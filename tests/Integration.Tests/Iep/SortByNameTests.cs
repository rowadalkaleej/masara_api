using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>A list of people that comes in pages, or is cut off, is sorted by the name that the page shows: <c>sort=nameEn</c> on an English one. In
/// every test three people have the Arabic names أ, ب and ج; in English the first is Zed, the second has no name and the third is Adam.</summary>
public sealed class SortByNameTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task ListsOfStaff_FollowTheNameThatIsShown()
    {
        using Planned p = await PlannedAsync();
        using HttpClient nora = await StaffAsync(p.World.Ahmed, "nora", AcademicCoordinator, Riyadh);
        (Guid teacher, Guid specialist) = (await Factory.RoleIdAsync(Teacher), await Factory.RoleIdAsync(Specialist));
        List<Guid> staff = [];
        foreach (string name in new[] { "first", "second", "third" })
        {
            staff.Add(await CreateUserAsync(p.World.Ahmed, name, (teacher, Riyadh), (specialist, Riyadh)));
        }

        await NameAsync("identity.users", "FullName", staff);

        string branch = $"/api/v1/education/branches/{Riyadh}";
        await AssertSortedAsync(nora, $"{branch}/teachers?", staff, "userId");
        await AssertSortedAsync(nora, $"{branch}/specialists?", staff, "userId");
        await AssertSortedAsync(p.Huda, $"{SchoolWorld.Absences(Riyadh)}/teachers?", staff, "id");
        await AssertSortedAsync(p.Huda, $"{IepUrl(Id(p.Iep))}/services/staff?", staff, "id");

        // Not in pages, but cut off after a number.
        await AssertCutOffAsync(p.Huda, $"/api/v1/diagnosis/students/{p.World.Student}/care-team/candidates", staff, "user", "id");
        await AssertCutOffAsync(p.Huda, $"{DiagnosisUrl(p.World.Diagnosis)}/assignees", staff, "user", "id");
        await AssertCutOffAsync(nora, $"{branch}/teachers/lookup", staff, "userId");

        // The users have their newest first when nothing is asked for, and can be turned around.
        const string users = "/api/v1/identity/users?search=masara.test";
        await AssertOrderAsync(p.World.Ahmed, $"{users}&sort=name", "id", staff[0], staff[1], staff[2]);
        await AssertOrderAsync(p.World.Ahmed, $"{users}&sort=nameEn", "id", staff[2], staff[0], staff[1]);
        await AssertOrderAsync(p.World.Ahmed, $"{users}&sort=-nameEn", "id", staff[1], staff[0], staff[2]);
        await AssertOrderAsync(p.World.Ahmed, $"{users}&sort=-NAMEEN", "id", staff[1], staff[0], staff[2]);
        await AssertOrderAsync(p.World.Ahmed, users, "id", staff[2], staff[1], staff[0]);

        // These are sorted after they were read.
        await NameAsync("identity.users", "FullName", staff, "adam");
        await AssertOrderAsync(nora, $"{branch}/specialists?sort=nameEn", "userId", staff[2], staff[0], staff[1]);
        await AssertCutOffAsync(p.Huda, $"/api/v1/diagnosis/students/{p.World.Student}/care-team/candidates", staff, "user", "id");
        await AssertCutOffAsync(p.Huda, $"{DiagnosisUrl(p.World.Diagnosis)}/assignees", staff, "user", "id");
        await AssertCutOffAsync(nora, $"{branch}/teachers/lookup", staff, "userId");

        await GiveOneNameAsync("identity.users", "FullName", staff);
        await AssertByIdAsync(nora, $"{branch}/teachers?", staff, "userId");
        await AssertByIdAsync(nora, $"{branch}/specialists?", staff, "userId");
        await AssertByIdAsync(p.Huda, $"{SchoolWorld.Absences(Riyadh)}/teachers?", staff, "id");
        await AssertByIdAsync(p.Huda, $"{IepUrl(Id(p.Iep))}/services/staff?", staff, "id");
        await AssertByIdAsync(p.World.Ahmed, $"{users}&sort=name&", staff, "id");

        async Task AssertCutOffAsync(HttpClient client, string url, IReadOnlyList<Guid> ids, params string[] path)
        {
            Assert.Equal([ids[0], ids[1], ids[2]], await OursAsync(url));
            Assert.Equal([ids[0], ids[1], ids[2]], await OursAsync($"{url}?sort=unknown"));
            Assert.Equal([ids[2], ids[0], ids[1]], await OursAsync($"{url}?sort=nameEn"));

            async Task<Guid[]> OursAsync(string of) => [.. (await ListAsync(client, of)).Select(c => path.Aggregate(c, (at, name) => at.GetProperty(name)).GetGuid()).Where(ids.Contains)];
        }
    }

    [Fact]
    public async Task ListsOfStudents_FollowTheNameThatIsShown()
    {
        using Planned p = await PlannedAsync();
        List<Guid> students =
        [
            p.World.Student, (await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002")).Student,
            (await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000003")).Student,
        ];
        await NameAsync("students.students", "FullNameAr", students);

        await AssertSortedAsync(p.World.Ahmed, $"{Students}?branchId={Riyadh}&", students, "id");
        await AssertSortedAsync(p.Mohamed, "/api/v1/iep/sessions/mine?", students, "student", "id");

        await Factory.ExecuteAsync("update students.students set \"StudentNumber\" = 'SORT-' || \"IdNumber\"");
        const string search = "/api/v1/iep/overview/search?search=sort-";
        await AssertOrderAsync(p.Huda, search, "student", students[0], students[1], students[2]);
        await AssertOrderAsync(p.Huda, $"{search}&sort=nameEn", "student", students[2], students[0], students[1]);

        await NameAsync("students.students", "FullNameAr", students, "adam");
        await AssertOrderAsync(p.Mohamed, "/api/v1/iep/sessions/mine?sort=nameEn", "student", students[2], students[0], students[1]);
        await AssertOrderAsync(p.Huda, $"{search}&sort=nameEn", "student", students[2], students[0], students[1]);

        await GiveOneNameAsync("students.students", "FullNameAr", students);
        await AssertByIdAsync(p.World.Ahmed, $"{Students}?branchId={Riyadh}&", students, "id");
        await AssertByIdAsync(p.Mohamed, "/api/v1/iep/sessions/mine?", students, "student", "id");
    }

    [Fact]
    public async Task TheStudentsOfATeacher_FollowTheNameThatIsShown()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);
        List<Guid> students = [];
        foreach (int i in new[] { 1, 2, 3 })
        {
            Guid student = Id(await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, saudi, $"130000000{i}"));
            await SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments",
                new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA }, HttpStatusCode.Created);
            students.Add(student);
        }

        await SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{Riyadh}/assignments", new
        {
            userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Math, groupId = w.GroupA, role = "Lead",
        }, HttpStatusCode.Created);
        await NameAsync("students.students", "FullNameAr", students);

        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);
        await AssertSortedAsync(noura, $"{Students}/assigned?branchId={Riyadh}&", students, "id");
    }

    /// <summary>Nothing waits for any of the three.</summary>
    [Fact]
    public async Task TheStudentsForWhomNothingWaits_FollowTheNameThatIsShown()
    {
        using SectionWorld w = await SectionWorldAsync();
        List<Guid> students = [];
        foreach (int i in new[] { 1, 2, 3 })
        {
            Guid student = await RegisterAsync(w.Ahmed, Riyadh, $"180000001{i}");
            await StartAsync(w.Huda, student);
            students.Add(student);
        }

        await NameAsync("students.students", "FullNameAr", students);

        await AssertSortedAsync(w.Huda, $"/api/v1/iep/overview/nothing-waits?branchId={Riyadh}&", students, "id");

        await NameAsync("students.students", "FullNameAr", students, "adam");
        await AssertOrderAsync(w.Huda, $"/api/v1/iep/overview/nothing-waits?branchId={Riyadh}&sort=nameEn", "id", students[2], students[0], students[1]);

        await GiveOneNameAsync("students.students", "FullNameAr", students);
        await AssertByIdAsync(w.Huda, $"/api/v1/iep/overview/nothing-waits?branchId={Riyadh}&", students, "id");
    }

    [Fact]
    public async Task TheGuardians_FollowTheNameThatIsShown()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(await StudentFileTests.SaudiAsync(sara), "1200000001")))
            .GetProperty("id").GetGuid();
        List<Guid> guardians = [];
        foreach (int i in new[] { 1, 2, 3 })
        {
            JsonElement added = await SendAsync(sara, HttpMethod.Post, $"{Students}/{student}/parents", new
            {
                parent = new { email = $"guardian{i}@parents.test", phone = $"050111111{i}", gender = "Male", nationalId = $"100000000{i}", person = new { firstNameAr = "خالد", familyNameAr = "التجريبي", idType = "NationalId" } },
                link = new { relation = i == 1 ? "Father" : "Uncle", hasAccess = i == 1 },
            }, HttpStatusCode.Created);
            guardians.Add(added.GetProperty("userId").GetGuid());
        }

        await NameAsync("identity.users", "FullName", guardians);

        await AssertSortedAsync(sara, $"{Students}/branches/{Riyadh}/parents?", guardians, "userId");

        await GiveOneNameAsync("identity.users", "FullName", guardians);
        await AssertByIdAsync(sara, $"{Students}/branches/{Riyadh}/parents?", guardians, "userId");
    }

    private async Task NameAsync(string table, string column, IReadOnlyList<Guid> ids, string third = "Adam")
    {
        foreach ((Guid id, string name, string? nameEn) in new[] { (ids[0], "أ", "Zed"), (ids[1], "ب", null), (ids[2], "ج", third) })
        {
            await Factory.ExecuteAsync(
                $"update {table} set \"{column}\" = @name, \"FullNameEn\" = nullif(@nameEn, '') where \"Id\" = @id", ("name", name), ("nameEn", nameEn ?? ""), ("id", id));
        }
    }

    /// <summary>The last one first, so that the rows lie in the database in another order than that of the ids.</summary>
    private async Task GiveOneNameAsync(string table, string column, IReadOnlyList<Guid> ids)
    {
        foreach (Guid id in ids.OrderDescending())
        {
            await Factory.ExecuteAsync($"update {table} set \"{column}\" = 'سمر', \"FullNameEn\" = 'Samar' where \"Id\" = @id", ("id", id));
        }
    }

    /// <summary>People of one name follow their ids, one to a page.</summary>
    /// <param name="list">Ends on ? or &amp;.</param>
    private static async Task AssertByIdAsync(HttpClient client, string list, IReadOnlyList<Guid> ids, params string[] path)
    {
        List<Guid> paged = [];
        int pages = (await GetAsync(client, $"{list}pageSize=1")).GetProperty("totalCount").GetInt32();
        for (int page = 1; page <= pages; page++)
        {
            paged.AddRange(IdsOf(await GetAsync(client, $"{list}pageSize=1&page={page}"), path));
        }

        Assert.Equal(ids.Order(), paged.Where(ids.Contains));
    }

    /// <summary>The order of the three, and no page repeats or skips anybody.</summary>
    /// <param name="list">Ends on ? or &amp;.</param>
    private static async Task AssertSortedAsync(HttpClient client, string list, IReadOnlyList<Guid> ids, params string[] path)
    {
        (Guid a, Guid b, Guid c) = (ids[0], ids[1], ids[2]);
        foreach ((string sort, Guid[] expected) in new[]
        {
            ("", new[] { a, b, c }), ("sort=name", [a, b, c]), ("sort=nameEn", [c, a, b]), ("sort=unknown", [a, b, c]),
        })
        {
            JsonElement whole = await GetAsync(client, $"{list}pageSize=100&{sort}");
            Guid[] all = Ids(whole);
            Assert.True(expected.SequenceEqual(all.Where(ids.Contains)), $"{list}{sort}: {whole}");
            List<Guid> paged = [];
            for (int page = 1; page <= (all.Length + 1) / 2; page++)
            {
                paged.AddRange(Ids(await GetAsync(client, $"{list}pageSize=2&page={page}&{sort}")));
            }

            Assert.Equal(all, paged);
        }

        Guid[] Ids(JsonElement page) => IdsOf(page, path);
    }

    private static Guid[] IdsOf(JsonElement page, string[] path) =>
        [.. page.GetProperty("items").EnumerateArray().Select(i => path.Aggregate(i, (of, name) => of.GetProperty(name)).GetGuid())];

    private static async Task AssertOrderAsync(HttpClient client, string url, string id, params Guid[] expected) =>
        Assert.Equal(expected, (await GetAsync(client, url)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty(id))
            .Select(i => i.ValueKind == JsonValueKind.Object ? Id(i) : i.GetGuid()).Where(expected.Contains));
}
