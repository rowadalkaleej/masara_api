using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Conversations;

/// <summary>What the home page of each role reads about Salem has no medication, no name of a medical file and no text of a message.</summary>
public sealed class HomePageSecrecyTests(ApiFactory factory) : ActivityRequestTestBase(factory)
{
    private const string Medication = "METHYL-TEST 5 mg";
    private const string FileName = "SECRET-REPORT.pdf";
    private const string Question = "SECRET-QUESTION";
    private const string Reply = "SECRET-REPLY";
    private const string Request = "SECRET-REQUEST";

    [Fact]
    public async Task NoHomePage_ShowsAMedication_TheNameOfAMedicalFile_OrTheTextOfAMessage()
    {
        (SectionWorld w, JsonElement iep) = await AtHomeAsync();
        using SectionWorld world = w;
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = Medication }));
        await AttachToAutismAsync(w);
        Guid question = await AskAsync(father, w.Student);
        await SendAsync(w.Huda, HttpMethod.Post, $"{Conversations}/{question}/messages", new { text = Reply }, HttpStatusCode.Created);
        await AskAsync(father, w.Student);
        Guid request = Id(await OpenBothAsync(w, Request));
        JsonElement service = Assert.Single(ListOf(iep, "sessionServices"));
        JsonElement session = (await ItemsAsync(w.Mohamed, $"/api/v1/iep/ieps/{Id(iep)}/{UrlOf(service, "/sessions/undated")}"))[0];
        await ReadAsync(SendVersionedAsync(w.Mohamed, HttpMethod.Post, $"/api/v1/iep/sessions/{Id(session)}/start", null, null));
        await DrainOutboxAsync();

        // All of it is there, for who opens it. Not the father: what he opened is no longer new.
        Assert.Contains(Medication, (await GetAsync(w.Huda, $"/api/v1/iep/ieps/{Id(iep)}")).GetRawText(), StringComparison.Ordinal);
        Assert.Contains(FileName, (await PageAsync(w.Huda, w.Student)).GetRawText(), StringComparison.Ordinal);
        string answered = (await ReadRequestAsync(w.Huda, question)).GetRawText();
        Assert.All([Question, Reply], text => Assert.Contains(text, answered, StringComparison.Ordinal));
        Assert.Contains(Request, (await ReadRequestAsync(w.Huda, request)).GetRawText(), StringComparison.Ordinal);

        string[] everyone = ["students/home", "education/home"];
        string[] overview = ["iep/overview/branches", $"iep/overview?branchId={Riyadh}", $"iep/overview/students/{w.Student}", $"iep/overview/nothing-waits?branchId={Riyadh}"];
        string[] careTeam =
        [
            "diagnosis/sections/mine", "diagnosis/care-team/my-students", "iep/pending-objectives/mine", "iep/sessions/mine", "iep/sessions/mine/needing-action",
            "iep/sessions/mine/today", "iep/attention-list/mine",
        ];
        string supervisors = await ReadAllAsync(
            w.Huda, [.. everyone, .. overview, "iep/pending-objectives/mine", "iep/overview/reports-of-who-left", $"conversations/branches/{Riyadh}/inbox/waiting"]);
        string specialists = await ReadAllAsync(w.Mohamed, [.. everyone, .. careTeam]);
        string guardians = await ReadAllAsync(
            father,
            [
                "students/my-children", "diagnosis/my-children/parent-items-to-answer", "conversations/activity-requests/to-do", "iep/my-children/reports/unopened",
                "conversations/mine/unopened", "iep/my-children/next-sessions",
            ]);
        string heads = await ReadAllAsync(w.Layla, [.. everyone, .. overview, "iep/overview/reports-of-who-left", "catalog/own-text?page=1&pageSize=1"]);
        string teachers = await ReadAllAsync(rami, [.. everyone, .. careTeam, "iep/accommodations/mine", $"students/assigned?branchId={Riyadh}&page=1&pageSize=5"]);
        string managers = await ReadAllAsync(sara, [.. everyone, .. overview, "diagnosis/care-team/uncovered"]);
        string coordinators = await ReadAllAsync(coordinator, [.. everyone, .. overview]);
        string administrators = await ReadAllAsync(w.Ahmed, [.. everyone, .. overview, "organization/overview"]);

        // The pages are about Salem and what was written. Rami teaches no group, so of the pages of a teacher only those of the care team have him.
        Assert.All(
            [supervisors, specialists, heads, teachers, managers, coordinators, administrators],
            read => Assert.Contains(w.Student.ToString(), read, StringComparison.Ordinal));

        // Whoever opens the overview has his branch, with his IEP on his page there.
        Assert.All([supervisors, heads, managers, coordinators, administrators], read => Assert.All(
            [Riyadh, Id(iep)], id => Assert.Contains(id.ToString(), read, StringComparison.Ordinal)));
        Assert.Contains(Id(session).ToString(), specialists, StringComparison.Ordinal);
        Assert.All([question, request], id => Assert.Contains(id.ToString(), guardians, StringComparison.Ordinal));
    }

    /// <summary>What these say, once none of it was found in there.</summary>
    private static async Task<string> ReadAllAsync(HttpClient client, string[] paths)
    {
        List<string> read = [];
        foreach (string path in paths)
        {
            string text = (await GetAsync(client, $"/api/v1/{path}")).GetRawText();
            Assert.All([Medication, FileName, Question, Reply, Request], secret => Assert.False(text.Contains(secret, StringComparison.Ordinal), $"{path} has {secret}."));
            read.Add(text);
        }

        return string.Join('\n', read);
    }

    private static async Task<Guid> AskAsync(HttpClient guardian, Guid student) => Id(await SendAsync(
        guardian, HttpMethod.Post, $"{Conversations}/questions", new { studentId = student, title = "الواجبات", message = Question }, HttpStatusCode.Created));

    private static async Task AttachToAutismAsync(SectionWorld w)
    {
        JsonElement autism = Assert.Single(Records(await PageAsync(w.Huda, w.Student)));
        using MultipartFormDataContent form = new() { { new StringContent("Report"), "kind" }, { new ByteArrayContent(Pdf), "file", FileName } };
        HttpResponseMessage attached = await w.Huda.PostAsync(TestApi.Url($"{Diagnosis}/medical-diagnoses/{Id(autism)}/files"), form);
        Assert.Equal(HttpStatusCode.Created, attached.StatusCode);
    }
}
