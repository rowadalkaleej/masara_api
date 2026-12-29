using System.Net;
using System.Text.Json;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 90, from issue 96: the files of a session that was held in a group are of one student only, and no guardian is ever shown one.</summary>
public sealed class SessionGroupFileTests(ApiFactory factory) : SessionGroupTestBase(factory)
{
    private const string HeldInGroup = "iep.session_files.held_in_group";
    private static readonly string[] SessionDetails = ["SessionDetailsAndNotes"];

    /// <summary>Started, with a film, and signed as it is.</summary>
    private static async Task<JsonElement> HoldWithFileAsync(GroupWorld g, JsonElement session)
    {
        await ReadAsync(TryStartAsync(g.Mohamed, session));
        await SessionFileTestBase.AddFileAsync(g.Mohamed, session, "Video");
        return await ReadAsync(TrySignSessionAsync(g.Mohamed, session, Record(), finishLater: true));
    }

    private static Task<HttpResponseMessage> TryShowAsync(GroupWorld g, JsonElement session) => SendVersionedAsync(
        g.Huda, HttpMethod.Put, SessionUrl(session, $"/files/{Id(ListIn(session, "files")[0])}/guardian-view"), new { isShown = true }, null);

    private static async Task AssertNotShownAsync(GroupWorld g, JsonElement session)
    {
        JsonElement read = await ReadSessionAsync(g.Huda, session);
        Assert.True(Is(read, "areFilesOfGroup"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, HeldInGroup, TryShowAsync(g, read));
    }

    /// <summary>He is marked as Not held by mistake, set back and entered as held. The other one is in the film.</summary>
    [Theory]
    [InlineData("still planned")]
    [InlineData("held meanwhile")]
    public async Task OneOfAPair_ThatIsSetBack_WasHeldInTheGroup_AndSoWasTheOther(string partner)
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        (JsonElement ofSalem, JsonElement ofOther) = (await SessionOfItemAsync(g.Mohamed, salems), await SessionOfItemAsync(g.Mohamed, others));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, ofSalem));
        Assert.Equal((0, 0), await StoredAsync());
        if (partner == "held meanwhile")
        {
            await HoldWithFileAsync(g, ofOther);
            Assert.False(Is(await ReadSessionAsync(g.Huda, ofOther), "areFilesOfGroup"));
        }

        await ReadAsync(TrySetBackAsync(g.Mohamed, ofSalem));

        Assert.Equal((2, 0), await StoredAsync());
        Assert.Equal("1+1*", await GroupsAsync(g, Today));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, ofSalem));
        if (partner == "still planned")
        {
            await HoldWithFileAsync(g, ofOther);
        }

        await SessionFileTestBase.AddFileAsync(g.Mohamed, ofSalem, "Video");
        foreach (JsonElement session in new[] { ofSalem, ofOther })
        {
            await AssertNotShownAsync(g, session);
        }
    }

    [Fact]
    public async Task WhoWasReallyAlone_IsNotInAGroup()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        (JsonElement ofSalem, JsonElement ofOther) = (await SessionOfItemAsync(g.Mohamed, salems), await SessionOfItemAsync(g.Mohamed, others));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, ofSalem));

        JsonElement held = await HoldWithFileAsync(g, ofOther);

        Assert.False(Is(await ReadSessionAsync(g.Huda, ofOther), "areFilesOfGroup"));
        await ReadAsync(TryShowAsync(g, held));
    }

    /// <summary>The other one has another day by then, so the two are not together any more.</summary>
    [Fact]
    public async Task OneThatIsSetBack_StaysAlone_WhenTheOtherIsOnAnotherDay()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        (JsonElement ofSalem, JsonElement ofOther) = (await SessionOfItemAsync(g.Mohamed, salems), await SessionOfItemAsync(g.Mohamed, others));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, ofSalem));
        await ReadAsync(TryPlanAsync(g.Huda, ofOther, Wednesday));

        await ReadAsync(TrySetBackAsync(g.Mohamed, ofSalem));

        Assert.Equal((0, 0), await StoredAsync());
        JsonElement held = await HoldWithFileAsync(g, ofSalem);
        Assert.False(Is(await ReadSessionAsync(g.Huda, ofSalem), "areFilesOfGroup"));
        await ReadAsync(TryShowAsync(g, held));
    }

    [Fact]
    public async Task OfThree_EachComesBackToThoseThatAreLeft()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        JsonElement thirds = ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Today));
        await ReadAsync(TryJoinAsync(g.Huda, thirds, others));
        JsonElement[] sessions = [.. await Task.WhenAll(new[] { salems, others, thirds }.Select(i => SessionOfItemAsync(g.Mohamed, i)))];

        // One goes, and the two others are still a group.
        await ReadAsync(TryNotHeldAsync(g.Mohamed, sessions[0]));
        Assert.Equal((2, 0), await StoredAsync());
        await ReadAsync(TrySetBackAsync(g.Mohamed, sessions[0]));
        Assert.Equal((3, 0), await StoredAsync());

        // Two go, and the last one is alone and held. Each that comes back finds those that are there.
        await ReadAsync(TryNotHeldAsync(g.Mohamed, sessions[0]));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, sessions[1]));
        Assert.Equal((0, 0), await StoredAsync());
        await HoldWithFileAsync(g, sessions[2]);
        await ReadAsync(TrySetBackAsync(g.Mohamed, sessions[0]));
        Assert.Equal((2, 0), await StoredAsync());
        await ReadAsync(TrySetBackAsync(g.Mohamed, sessions[1]));
        Assert.Equal((3, 0), await StoredAsync());
        Assert.Equal("1+1*+1*", await GroupsAsync(g, Today));
        await AssertNotShownAsync(g, sessions[2]);
    }

    /// <summary>The lock of the branch comes first, as for every change that puts a session into a group.</summary>
    [Fact]
    public async Task OfTwoThatAreSetBackAtOnce_TheSecondFindsTheFirst()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        (JsonElement ofSalem, JsonElement ofOther) = (await SessionOfItemAsync(g.Mohamed, salems), await SessionOfItemAsync(g.Mohamed, others));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, ofSalem));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, ofOther));

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(() => TrySetBackAsync(g.Mohamed, ofSalem), () => TrySetBackAsync(g.Huda, ofOther));

        foreach (HttpResponseMessage answer in answers)
        {
            await ReadAsync(Task.FromResult(answer));
        }

        Assert.Equal((2, 0), await StoredAsync());
    }

    [Fact]
    public async Task AFile_IsSavedForOneStudentOnly_AndIsNeverShownToAGuardian()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        await ReadAsync(TryStartGroupAsync(g.Mohamed, GroupOf(salems)));
        (JsonElement ofSalem, JsonElement ofOther) = (await SessionOfItemAsync(g.Mohamed, salems), await SessionOfItemAsync(g.Mohamed, others));

        ofSalem = await SessionFileTestBase.AddFileAsync(g.Mohamed, ofSalem, "Photo");

        JsonElement file = Assert.Single(ListIn(ofSalem, "files"));
        Assert.Empty(ListIn(await ReadSessionAsync(g.Mohamed, ofOther), "files"));
        string ofOtherFile = SessionUrl(ofOther, $"/files/{Id(file)}");
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.session_files.not_found", g.Mohamed.GetAsync(TestApi.Url(ofOtherFile)));

        // Turned on for the IEP, and the session is read. The files are not.
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await ReadAsync(TryPutAsync(g.Huda, await OnlyIepAsync(g.Huda, g.Salem), "guardian-view", new { guardianSees = SessionDetails }));
        await ReadAsync(TrySignSessionAsync(g.Mohamed, ofSalem, Record(Score(Own(g.P.Iep, "Counts to ten"), 5))));
        await AssertNeverShownAsync();

        // Its student goes to another branch, where the session is in no group any more.
        await Factory.ExecuteAsync("update iep.iep_sessions set \"GroupId\" = null");
        await AssertNeverShownAsync();

        // Whatever a row says, the page of the guardian does not have it.
        await Factory.ExecuteAsync("update iep.iep_session_files set \"IsShownToGuardians\" = true");
        string sessions = $"/api/v1/iep/my-children/{g.Salem}/ieps/{Id(g.P.Iep)}";
        JsonElement read = Assert.Single(await ItemsAsync(father, $"{sessions}/sessions"));
        Assert.Equal(("Complete", 0), (Text(read, "status"), ListIn(read, "files").Length));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.session_files.not_found", father.GetAsync(TestApi.Url($"{sessions}/session-files/{Id(file)}")));

        async Task AssertNeverShownAsync()
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, HeldInGroup, SendVersionedAsync(
                g.Huda, HttpMethod.Put, SessionUrl(ofSalem, $"/files/{Id(file)}/guardian-view"), new { isShown = true }, null));
            JsonElement seen = await ReadSessionAsync(g.Huda, ofSalem);
            Assert.Equal((true, false), (Is(seen, "areFilesOfGroup"), Is(ListIn(seen, "files")[0], "canShow")));

            // Nobody else is told that others were there.
            Assert.False(Is(await ReadSessionAsync(g.Mohamed, ofSalem), "areFilesOfGroup"));
        }
    }
}
