using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the one placement of an IEP.</summary>
public sealed class IepPlacementTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    [Fact]
    public async Task AnIep_HasOnePlacement_AndAnotherOneTakesItsPlace()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Assert.True(IsNull(iep, "placement"));

        foreach (string kind in new[] { "SpecialClass", "ResourceRoom", "FullInclusion", "PartialInclusion" })
        {
            JsonElement read = await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind }));
            Assert.Equal((kind, null, null), PlacementOf(read));
        }

        // There is no route to add a second one.
        using HttpResponseMessage added = await TryPostAsync(w.Huda, iep, "placement", new { kind = "ResourceRoom" });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, added.StatusCode);

        await SetStatusAsync(Id(iep), "Active");
        await ReadAsync(TryPutAsync(w.Layla, iep, "placement", new { kind = "PartialInclusion", periodsPerWeek = 6, sharedActivities = " الرياضة والفن " }));
        Assert.Equal(("PartialInclusion", 6, "الرياضة والفن"), PlacementOf(await OnlyIepAsync(w.Mohamed, w.Student)));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("PlacementChosen", "layla"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("periodsPerWeek", null, "6"), ("sharedActivities", null, "الرياضة والفن")], ChangesOf(line));

        // The same again is no edit.
        await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "PartialInclusion", periodsPerWeek = 6, sharedActivities = "الرياضة والفن" }));
        Assert.Equal(6, (await HistoryAsync(w.Huda, iep)).Length);

        // Another placement clears the two fields.
        Assert.Equal(("FullInclusion", null, null), PlacementOf(await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "FullInclusion" }))));
        Assert.Equal(
            [("placement", "PartialInclusion", "FullInclusion"), ("periodsPerWeek", "6", null), ("sharedActivities", "الرياضة والفن", null)],
            ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
        Assert.Equal(6, await RaisedAsync("IepPlacementChanged"));
        await DrainOutboxAsync();
        Assert.Equal(6, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);
    }

    [Fact]
    public async Task ThePlacement_IsChecked_AndTheTwoFieldsAreRefusedForTheOthers_ByTheDatabaseToo()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);

        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "placement", new { }), "kind");
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "Home" }), "kind");
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "PartialInclusion", periodsPerWeek = 0 }), "periodsPerWeek");
        await AssertInvalidAsync(
            TryPutAsync(w.Huda, iep, "placement", new { kind = "PartialInclusion", sharedActivities = new string('a', 2001) }), "sharedActivities");
        foreach (string kind in new[] { "SpecialClass", "ResourceRoom", "FullInclusion" })
        {
            await AssertInvalidAsync(
                TryPutAsync(w.Huda, iep, "placement", new { kind, periodsPerWeek = 6, sharedActivities = "الفن" }), "periodsPerWeek", "sharedActivities");
        }

        Assert.True(IsNull(await OnlyIepAsync(w.Huda, w.Student), "placement"));
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(
            "update iep.ieps set \"PlacementKind\" = 'SpecialClass', \"PlacementPeriodsPerWeek\" = 6 where \"Id\" = @id", ("id", Id(iep))));
        Assert.Equal("ck_ieps_partial_inclusion", refused.ConstraintName);
    }

    [Fact]
    public async Task OnlyASupervisorChoosesIt_WhileTheIepIsOpen()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);

        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Put, "placement", new { kind = "ResourceRoom" }));

        await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "ResourceRoom" }, Version(iep)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryPutAsync(w.Layla, iep, "placement", new { kind = "SpecialClass" }, Version(iep)));
        await SetStatusAsync(Id(iep), "Cancelled");
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPutAsync(w.Huda, iep, "placement", new { kind = "SpecialClass" }));
    }

    private static (string? Kind, int? Periods, string? Shared) PlacementOf(JsonElement iep)
    {
        JsonElement placement = iep.GetProperty("placement");
        return (Text(placement, "kind"), Number(placement, "periodsPerWeek"), Text(placement, "sharedActivities"));
    }
}
