using System.Net;
using System.Text.Json;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>Migration <c>ConsentHistory</c> on a database that has consents already: down keeps the current one of each
/// diagnosis, and up again gives each an id of its own.</summary>
public sealed class ConsentUpgradeTests(ApiFactory factory) : SectionTestBase(factory)
{
    private const string BeforeTheHistory = "20261226100955_SignedRatingMeanings";

    [Fact]
    public async Task DownAndUpAgain_KeepsTheCurrentConsentOfEachDiagnosis_WithItsFile()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid[] diagnoses = [await StartAsync(w.Huda, w.Student), await StartAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000002"))];
        await ReadAsync(TryConsentAsync(w.Huda, diagnoses[0]));
        Guid[] current = [await SaveAsync(diagnoses[0]), await SaveAsync(diagnoses[1])];
        await ReadAsync(w.Huda.GetAsync(TestApi.Url($"{DiagnosisUrl(diagnoses[0])}/consents/{current[0]}/openings")));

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

        foreach (Guid diagnosis in diagnoses)
        {
            Guid consent = Id((await GetAsync(w.Huda, DiagnosisUrl(diagnosis))).GetProperty("consent"));
            HttpResponseMessage opened = await w.Huda.GetAsync(TestApi.Url($"{DiagnosisUrl(diagnosis)}/consents/{consent}/file"));
            Assert.Equal((HttpStatusCode.OK, Pdf.Length), (opened.StatusCode, (await opened.Content.ReadAsByteArrayAsync()).Length));
        }

        async Task<Guid> SaveAsync(Guid diagnosis) => Id((await ReadAsync(TryConsentAsync(w.Huda, diagnosis))).GetProperty("consent"));
    }
}
