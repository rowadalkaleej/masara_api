using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>The catalog's goals: by domain, and by subject when the domain is Academic.</summary>
public sealed class GoalCatalogTests(ApiFactory factory) : ObjectiveTestBase(factory)
{
    [Fact]
    public async Task AHeadSupervisor_AddsAndEditsAGoal_AndNobodyElseDoes()
    {
        using HttpClient layla = await LaylaAsync();
        Guid domain = await CreateAsync(layla, Domains, Named("COG"));
        Guid goal = await CreateAsync(layla, Goals, Named("GOAL", parentId: domain));

        await SendAsync(layla, HttpMethod.Put, $"{Goals}/{goal}", Named("GOAL", "Renamed", domain), HttpStatusCode.OK);
        JsonElement found = Assert.Single(await ItemsAsync(layla, $"{Goals}?search=renamed"));
        Assert.Equal("Renamed GOAL", found.GetProperty("nameEn").GetString());
        Assert.True(found.GetProperty("isEffectivelyActive").GetBoolean());

        foreach (HttpClient reader in await ReadersAsync())
        {
            await GetAsync(reader, $"{Goals}/{goal}");
            await SendAsync(reader, HttpMethod.Post, Goals, Named("NEW", parentId: domain), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Put, $"{Goals}/{goal}", Named("GOAL", "Changed", domain), HttpStatusCode.Forbidden);
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, Goals, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Post, Goals, Named("NEW", parentId: domain), HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Put, $"{Goals}/{goal}", Named("GOAL", "Changed", domain), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AGoal_BelongsToADomain_AndNamesASubjectOnlyWhenTheDomainIsAcademic()
    {
        using HttpClient layla = await LaylaAsync();
        Guid subject = await SubjectAsync("MTH");
        Guid academic = await CreateAsync(layla, Domains, Named("ACD"));
        Guid motor = await CreateAsync(layla, Domains, Named("GM"));

        await AssertInvalidAsync(layla, Goals, Named("LOOSE"), "parentId");
        await AssertInvalidAsync(layla, Goals, Named("NOWHERE", parentId: Guid.CreateVersion7()), "parentId");
        await AssertInvalidAsync(layla, Goals, Named("COUNT", parentId: academic), "attributes.subject");
        await AssertInvalidAsync(layla, Goals, Named("COUNT", parentId: academic, attributes: new { subject = motor }), "attributes.subject");
        await AssertInvalidAsync(layla, Goals, Named("WALK", parentId: motor, attributes: new { subject }), "attributes.subject");
        Assert.Empty(await ItemsAsync(layla, Goals));

        Guid count = await CreateAsync(layla, Goals, Named("COUNT", parentId: academic, attributes: new { subject }));
        await CreateAsync(layla, Goals, Named("WALK", parentId: motor));
        JsonElement read = await GetAsync(layla, $"{Goals}/{count}");
        Assert.Equal("ACD", Assert.Single(read.GetProperty("ancestors").EnumerateArray()).GetProperty("code").GetString());
        Assert.Equal("MTH", Assert.Single(read.GetProperty("references").GetProperty("subject").EnumerateArray()).GetProperty("code").GetString());

        Assert.Equal(["COUNT"], Codes(await ItemsAsync(layla, $"{Goals}?subject={subject}")));
        Assert.Equal(["WALK"], Codes(await ItemsAsync(layla, $"{Goals}?parentId={motor}")));

        // Moved out of the Academic domain, it loses its subject.
        await SendAsync(layla, HttpMethod.Put, $"{Goals}/{count}", Named("COUNT", parentId: motor, attributes: new { subject }), HttpStatusCode.BadRequest);
        await SendAsync(layla, HttpMethod.Put, $"{Goals}/{count}", Named("COUNT", parentId: motor), HttpStatusCode.OK);
    }

    [Fact]
    public async Task TheSameGoal_CanBeWrittenForTwoSubjects()
    {
        using HttpClient layla = await LaylaAsync();
        Guid academic = await CreateAsync(layla, Domains, Named("ACD"));
        Guid arabic = await SubjectAsync("ARB");
        Guid english = await SubjectAsync("ENG");
        object Reads(string code, Guid subject) => new { code, nameAr = "يقرأ نصاً قصيراً", nameEn = "Reads a short text", parentId = academic, attributes = new { subject } };

        await CreateAsync(layla, Goals, Reads("READ-A", arabic));
        await CreateAsync(layla, Goals, Reads("READ-E", english));

        Assert.Equal(["READ-A", "READ-E"], Codes(await ItemsAsync(layla, $"{Goals}?search=short text")));
    }
}
