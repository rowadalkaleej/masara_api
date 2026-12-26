using System.Net;
using System.Text;
using System.Text.Json;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>Migration <c>ConsentHistory</c> on a database that has consents already: down keeps the current one of each
/// diagnosis, and up again gives each an id of its own.</summary>
public sealed class ConsentUpgradeTests(ApiFactory factory) : DiagnosisTestBase(factory)
{
    private const string BeforeTheHistory = "20261226100955_SignedRatingMeanings";

    [Fact]
    public async Task DownAndUpAgain_KeepsTheCurrentConsentOfEachDiagnosis_WithItsFile()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid[] diagnoses = [await StartAsync(w.Huda, w.Student), await StartAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000002"))];
        await SaveAndOpenAsync(diagnoses[0], "replaced");
        await SaveAndOpenAsync(diagnoses[0], "first");
        await SaveAndOpenAsync(diagnoses[1], "second");

        await using (AsyncServiceScope services = Factory.Services.CreateAsyncScope())
        {
            DbContext context = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                .Single(c => c.Model.GetDefaultSchema() == "diagnosis");
            try
            {
                await context.GetService<IMigrator>().MigrateAsync(BeforeTheHistory);
                Assert.Equal(2, await Factory.ScalarAsync<long>("select count(*) from diagnosis.consents_on_file"));
            }
            finally
            {
                await context.Database.MigrateAsync();
            }
        }

        foreach ((Guid diagnosis, string content) in diagnoses.Zip(["first", "second"]))
        {
            JsonElement read = await GetAsync(w.Huda, DiagnosisUrl(diagnosis));
            Assert.Empty(read.GetProperty("earlierConsents").EnumerateArray());
            Assert.Equal($"%PDF-1.7 {content}", await OpenAsync(diagnosis, read));
        }

        async Task SaveAndOpenAsync(Guid diagnosis, string content) => await OpenAsync(diagnosis,
            await ReadAsync(TryConsentAsync(w.Huda, diagnosis, content: Encoding.UTF8.GetBytes($"%PDF-1.7 {content}"))));

        async Task<string> OpenAsync(Guid diagnosis, JsonElement read)
        {
            HttpResponseMessage opened = await w.Huda.GetAsync(
                TestApi.Url($"{DiagnosisUrl(diagnosis)}/consents/{Id(read.GetProperty("consent"))}/file"));
            Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
            return await opened.Content.ReadAsStringAsync();
        }
    }
}
