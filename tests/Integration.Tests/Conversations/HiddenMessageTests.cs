using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>A Supervisor hides a guardian's message; it is kept, and readers get a line in its place.</summary>
public sealed class HiddenMessageTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task ASupervisorOfTheBranch_AndTheHeadSupervisor_HideAGuardiansMessage()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        JsonElement first = await WriteWithFilesAsync(khaled, question, "كلام مسيء", [TestFile.Image()]);
        JsonElement second = await WriteWithFilesAsync(await w.HindAsync(), question, "كلام آخر", [TestFile.Pdf()]);

        await HideAsync(await w.HudaAsync(), question, Id(first));
        await HideAsync(await w.LaylaAsync(), question, Id(second));

        foreach (HttpClient reader in new[] { khaled, await w.HindAsync(), await w.HudaAsync(), await w.LaylaAsync() })
        {
            JsonElement[] messages = Messages(await ReadConversationAsync(reader, question));
            Assert.Equal(["Normal", "Hidden", "Hidden"], messages.Select(m => Text(m, "state")));
            Assert.All(messages[1..], MessageChangeTests.AssertEmptyLine);
            foreach (JsonElement message in new[] { first, second })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await OpenFileAsync(reader, question, Id(Attachments(message)[0]))).StatusCode);
            }
        }
    }

    [Fact]
    public async Task ASupervisorsMessage_IsNotHidden()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid hudas = Id(await WriteAsync(await w.HudaAsync(), question, "رد هدى"));

        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.OmarAsync(), await w.LaylaAsync() })
        {
            Assert.Equal("conversations.messages.cannot_be_hidden", Text(await HideAsync(supervisor, question, hudas, HttpStatusCode.Forbidden), "code"));
        }

        Assert.Equal("رد هدى", Text(await ReadMessageAsync(await w.KhaledAsync(), question, hudas), "text"));
    }

    [Fact]
    public async Task AGuardian_HidesNothing_AndThoseWhoTakeNoPart_FindNothing()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        Guid khaleds = Id(Messages(question)[0]);
        Guid hudas = Id(await WriteAsync(await w.HudaAsync(), id, "رد هدى"));

        foreach (HttpClient guardian in new[] { await w.KhaledAsync(), await w.HindAsync() })
        {
            foreach (Guid message in new[] { khaleds, hudas })
            {
                Assert.Equal("conversations.messages.hiding_not_allowed", Text(await HideAsync(guardian, id, message, HttpStatusCode.Forbidden), "code"));
            }
        }

        foreach (HttpClient outsider in new[]
        {
            await w.ReemAsync(), await w.MaryamAsync(), await w.ManalAsync(), await w.CareTeamMemberAsync(), await w.YaraAsync(),
        })
        {
            await HideAsync(outsider, id, khaleds, HttpStatusCode.NotFound);
        }

        Assert.All(Messages(await ReadConversationAsync(await w.KhaledAsync(), id)), m => Assert.Equal("Normal", Text(m, "state")));
    }

    [Fact]
    public async Task ASupervisorWhoTakesPartAsAGuardian_HidesNothing_AndReadsNoAudit()
    {
        using ConversationWorld w = await WorldAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);

        JsonElement refused = await HideAsync(await w.HudaAsync(), Id(question), Id(Messages(question)[0]), HttpStatusCode.Forbidden);
        Assert.Equal("conversations.messages.hiding_not_allowed", Text(refused, "code"));
        AssertMayModerate(await ReadConversationAsync(await w.HudaAsync(), Id(question)), false);
        await AuditAsync(await w.HudaAsync(), Id(question), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AConversation_SaysWhetherItsReaderHidesMessagesAndReadsTheAudit()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);

        AssertMayModerate(question, false);
        foreach ((HttpClient reader, bool may) in new[]
        {
            (await w.KhaledAsync(), false), (await w.HindAsync(), false), (await w.HudaAsync(), true), (await w.LaylaAsync(), true),
        })
        {
            AssertMayModerate(await ReadConversationAsync(reader, Id(question)), may);
        }
    }

    [Fact]
    public async Task AHiddenMessage_IsKept_AndNotEditedDeletedOrHiddenAgain()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid message = Id(await WriteWithFilesAsync(khaled, question, "كلام مسيء", [TestFile.Pdf()]));
        await HideAsync(await w.HudaAsync(), question, message);

        await EditAsync(khaled, question, message, "تغيير", HttpStatusCode.Conflict);
        await DeleteAsync(khaled, question, message, HttpStatusCode.Conflict);
        await HideAsync(await w.LaylaAsync(), question, message, HttpStatusCode.Conflict);

        Assert.Equal("Hidden", Text(await ReadMessageAsync(khaled, question, message), "state"));
        await AssertStillStoredAsync(message, "كلام مسيء", TestFile.Pdf());
    }

    private static void AssertMayModerate(JsonElement conversation, bool expected)
    {
        Assert.Equal(expected, conversation.GetProperty("canHideMessages").GetBoolean());
        Assert.Equal(expected, conversation.GetProperty("canReadAudit").GetBoolean());
    }
}
