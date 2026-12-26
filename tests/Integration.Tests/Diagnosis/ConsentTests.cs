using System.Net;
using System.Text.Json;
using BuildingBlocks.Files;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>
/// The consent on file: who opened its scan, and the earlier ones that a new one replaced. Mohamed is on the care team.
/// </summary>
public sealed class ConsentTests(ApiFactory factory) : SectionTestBase(factory)
{
    private const string NoConsent = "diagnosis.consent.not_found";
    private const string NoDiagnosis = "diagnosis.educational_diagnoses.not_found";

    [Fact]
    public async Task EveryReaderOpensTheConsentFile_AndEachOpeningIsLoggedForTheSupervisors()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await AddMemberAsync(w.Huda, w.Student, await Factory.UserIdAsync("rami@masara.test"));
        Guid consent = await SaveAsync(w.Huda, w.Diagnosis);

        // Neither saving nor reading the diagnosis is an opening.
        Assert.Empty(await ListAsync(w.Huda, OpeningsOf(w.Diagnosis, consent)));

        foreach (HttpClient reader in new[] { w.Huda, w.Layla, w.Ahmed, manager, coordinator, teacher })
        {
            HttpResponseMessage opened = await OpenAsync(reader, w.Diagnosis, consent);
            Assert.Equal((HttpStatusCode.OK, "application/pdf"), (opened.StatusCode, opened.Content.Headers.ContentType?.MediaType));
            Assert.Equal(Pdf, await opened.Content.ReadAsByteArrayAsync());
            Assert.True(opened.Headers.CacheControl is { Private: true, NoCache: true });
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NoDiagnosis, OpenAsync(w.Omar, w.Diagnosis, consent));

        foreach (HttpClient supervisor in new[] { w.Huda, w.Layla })
        {
            JsonElement[] openings = await ListAsync(supervisor, OpeningsOf(w.Diagnosis, consent));
            Assert.Equal(["rami", "nora", "sara"], openings.Take(3).Select(o => Text(o.GetProperty("openedBy"), "fullName")));
            Assert.Equal(["layla", "huda"], openings.TakeLast(2).Select(o => Text(o.GetProperty("openedBy"), "fullName")));
            Assert.Equal(6, openings.Length);
            Assert.All(openings, o => AssertNow(o, "openedAt"));
        }

        // Also for those who may open the file there is no such log.
        foreach (HttpClient reader in new[] { w.Ahmed, manager, coordinator, teacher })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoConsent, reader.GetAsync(TestApi.Url(OpeningsOf(w.Diagnosis, consent))));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NoDiagnosis, w.Omar.GetAsync(TestApi.Url(OpeningsOf(w.Diagnosis, consent))));
    }

    [Fact]
    public async Task WhenTheOpeningCannotBeLogged_TheFileIsNotServed()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid consent = await SaveAsync(w.Huda, w.Diagnosis);

        await WhileNoRowCanBeAddedAsync("consent_openings", async () =>
        {
            HttpResponseMessage failed = await OpenAsync(w.Huda, w.Diagnosis, consent);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.DoesNotContain("%PDF", await failed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        });

        Assert.Equal(HttpStatusCode.OK, (await OpenAsync(w.Huda, w.Diagnosis, consent)).StatusCode);
        Assert.Single(await ListAsync(w.Huda, OpeningsOf(w.Diagnosis, consent)));
    }

    [Fact]
    public async Task AFileThatIsNotInTheStorage_IsNotLoggedAsOpened()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid consent = await SaveAsync(w.Huda, w.Diagnosis);
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IFileStorage>().DeleteAsync(
                await Factory.ScalarAsync<string>("select \"StorageKey\" from diagnosis.consents_on_file"));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NoConsent, OpenAsync(w.Huda, w.Diagnosis, consent));

        Assert.Empty(await ListAsync(w.Huda, OpeningsOf(w.Diagnosis, consent)));
    }

    [Fact]
    public async Task AReplacedConsent_StaysAsHistory_ThatOnlySupervisorsSeeAndOpen_AlsoOnceTheDiagnosisIsClosed()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        await AddMemberAsync(w.Huda, w.Student, w.MohamedId);
        Assert.Empty(Earlier(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))));

        Guid first = await SaveAsync(w.Huda, w.Diagnosis, "2026-10-01", "first.pdf", "%PDF-1.7 first"u8.ToArray());
        await OpenAsync(manager, w.Diagnosis, first);
        Guid second = await SaveAsync(w.Layla, w.Diagnosis, "2026-10-02", "second.pdf", "%PDF-1.7 second"u8.ToArray());
        Guid third = await SaveAsync(w.Huda, w.Diagnosis, "2026-10-03", "third.pdf", "%PDF-1.7 third"u8.ToArray());
        await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Post, $"{DiagnosisUrl(w.Diagnosis)}/cancel", new { reason = (string?)null }, null));

        foreach (HttpClient supervisor in new[] { w.Huda, w.Layla })
        {
            JsonElement read = await GetAsync(supervisor, DiagnosisUrl(w.Diagnosis));
            Assert.Equal((third, "third.pdf"), (Id(read.GetProperty("consent")), Text(read.GetProperty("consent"), "fileName")));
            JsonElement[] earlier = Earlier(read);
            Assert.Equal(
                [(second, "2026-10-02", "second.pdf", "layla"), (first, "2026-10-01", "first.pdf", "huda")],
                earlier.Select(e => e.GetProperty("consent")).Select(c =>
                    (Id(c), Text(c, "consentDate")!, Text(c, "fileName")!, Text(c.GetProperty("recordedBy"), "fullName")!)));
            Assert.All(earlier, e => AssertNow(e, "replacedAt"));
            Assert.Equal("%PDF-1.7 first", await (await OpenAsync(supervisor, w.Diagnosis, first)).Content.ReadAsStringAsync());
        }

        // Someone who had the page open still has the address of the replaced file.
        foreach (HttpClient reader in new[] { manager, w.Ahmed, w.Mohamed })
        {
            Assert.True(IsNull(await GetAsync(reader, DiagnosisUrl(w.Diagnosis)), "earlierConsents"));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoConsent, OpenAsync(reader, w.Diagnosis, first));
            Assert.Equal(HttpStatusCode.OK, (await OpenAsync(reader, w.Diagnosis, third)).StatusCode);
        }

        // Each file has its own log, and a refusal is not in it.
        Assert.Equal(["layla", "huda", "sara"],
            (await ListAsync(w.Huda, OpeningsOf(w.Diagnosis, first))).Select(o => Text(o.GetProperty("openedBy"), "fullName")));
        Assert.Empty(await ListAsync(w.Huda, OpeningsOf(w.Diagnosis, second)));
    }

    [Fact]
    public async Task AConsentIsFoundOnlyUnderItsOwnDiagnosis()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid other = await StartAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000002"));
        Guid consent = await SaveAsync(w.Huda, other);

        foreach (Guid unknown in new[] { consent, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoConsent, OpenAsync(w.Huda, w.Diagnosis, unknown));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoConsent, w.Huda.GetAsync(TestApi.Url(OpeningsOf(w.Diagnosis, unknown))));
        }

        Assert.Empty(await ListAsync(w.Huda, OpeningsOf(other, consent)));
    }

    private static JsonElement[] Earlier(JsonElement diagnosis) => [.. diagnosis.GetProperty("earlierConsents").EnumerateArray()];

    /// <summary>Saves a consent and returns its id.</summary>
    private static async Task<Guid> SaveAsync(
        HttpClient supervisor, Guid diagnosis, string date = "2026-10-01", string fileName = "consent.pdf", byte[]? content = null) =>
        Id((await ReadAsync(TryConsentAsync(supervisor, diagnosis, date, fileName, content))).GetProperty("consent"));

    private static string ConsentUrl(Guid diagnosis, Guid consent) => $"{DiagnosisUrl(diagnosis)}/consents/{consent}";

    private static string OpeningsOf(Guid diagnosis, Guid consent) => $"{ConsentUrl(diagnosis, consent)}/openings";

    private static Task<HttpResponseMessage> OpenAsync(HttpClient client, Guid diagnosis, Guid consent) =>
        client.GetAsync(TestApi.Url($"{ConsentUrl(diagnosis, consent)}/file"));
}
