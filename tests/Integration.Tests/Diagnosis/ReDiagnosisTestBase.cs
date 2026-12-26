using System.Net;
using System.Text.Json;
using BuildingBlocks.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>What the tests of a re-diagnosis and of a late medical diagnosis share.</summary>
public abstract class ReDiagnosisTestBase(ApiFactory factory) : ApprovalTestBase(factory)
{
    protected const string StudentNotFound = "diagnosis.students.not_found";
    protected const string NoApproved = "diagnosis.educational_diagnoses.no_approved_diagnosis";
    protected const string AlreadyOpen = "diagnosis.educational_diagnoses.already_open";

    protected static string ReDiagnosesOf(Guid student) => $"{Diagnosis}/students/{student}/re-diagnoses";

    /// <param name="useNewVersionOf">The checklists to take in their new version.</param>
    protected static Task<HttpResponseMessage> TryStartAgainAsync(HttpClient client, Guid student, params Guid[] useNewVersionOf) =>
        SendVersionedAsync(client, HttpMethod.Post, ReDiagnosesOf(student), new { useNewVersionOf }, null);

    protected static Task<JsonElement> StartAgainAsync(HttpClient client, Guid student, params Guid[] useNewVersionOf) =>
        ReadAsync(TryStartAgainAsync(client, student, useNewVersionOf), HttpStatusCode.Created);

    protected static Task<HttpResponseMessage> TryOptionsAsync(HttpClient client, Guid student) =>
        client.GetAsync(TestApi.Url($"{Diagnosis}/students/{student}/re-diagnosis-options"));

    /// <summary>The page of the section of this discipline.</summary>
    protected static async Task<JsonElement> SectionOfAsync(HttpClient client, JsonElement diagnosis, Guid discipline) =>
        await GetAsync(client, SectionUrl(Id(SectionsOf(diagnosis).Single(s => Id(s.GetProperty("discipline")) == discipline))));

    protected async Task RunJobAsync(string name)
    {
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == name).RunAsync(CancellationToken.None);
        }

        await DrainOutboxAsync();
    }

    /// <summary>What someone was told from one template, after the clock moved on.</summary>
    protected async Task<JsonElement[]> ToldLaterAsync(string name, Guid? branch, string templateKey)
    {
        using HttpClient client = await Factory.SignInAsync($"{name}@masara.test", NewPassword, branch);
        return await ToldAsync(client, templateKey);
    }
}
