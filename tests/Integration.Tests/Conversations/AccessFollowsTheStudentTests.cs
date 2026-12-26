using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>Who has a conversation follows from the student as they are now, and what was written stays.</summary>
public sealed class AccessFollowsTheStudentTests(ApiFactory factory) : LiveTestBase(factory)
{
    [Fact]
    public async Task ABranchMove_HandsTheWholeHistoryOver_AndTheOldBranchKeepsNothing()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        HttpClient huda = await w.HudaAsync();
        HttpClient reem = await w.ReemAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
        Guid open = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, message: "سؤال"));
        JsonElement file = await WriteWithFilesAsync(await w.KhaledAsync(), open, "ملف", [TestFile.Pdf()]);
        await WriteAsync(huda, open, "رد هدى");
        await EditAsync(huda, open, Id(await WriteAsync(huda, open, "قبل التعديل")), "بعد التعديل");
        Guid closed = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await CloseAsync(huda, closed);

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);

        Assert.Equal(new[] { open, closed }.Order(), (await BranchInboxAsync(reem, Jeddah)).Select(Id).Order());
        JsonElement read = await ReadConversationAsync(reem, open);
        Assert.Equal(["سؤال", "ملف", "رد هدى", "بعد التعديل"], Messages(read).Select(m => Text(m, "text")));
        Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(reem, open, Id(Attachments(file)[0]))).StatusCode);
        Assert.Equal("قبل التعديل", Text(Assert.Single((await AuditAsync(reem, open)).EnumerateArray()), "oldText"));
        await WriteAsync(reem, open, "رد ريم");

        Assert.Empty(await BranchInboxAsync(huda, Riyadh));
        foreach (Guid id in new[] { open, closed })
        {
            await ReadConversationAsync(huda, id, HttpStatusCode.NotFound);
            await WriteAsync(huda, id, "رد", HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task AGuardianWhoLostAccess_HasNothingOfIt_AndTheirMessagesStayForTheOthers()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student, message: "سؤال خالد"));
        JsonElement message = await WriteWithFilesAsync(khaled, id, "ملف خالد", [TestFile.Pdf()]);
        await Factory.ProcessOutboxAsync();

        await TakeKhaledsAccessAsync(w);

        await ReadConversationAsync(khaled, id, HttpStatusCode.NotFound);
        await WriteAsync(khaled, id, "رد", HttpStatusCode.NotFound);
        await EditAsync(khaled, id, Id(message), "نص جديد", HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.NotFound, (await OpenFileAsync(khaled, id, Id(Attachments(message)[0]))).StatusCode);
        Assert.Empty(await MyConversationsAsync(khaled));

        await WriteAsync(await w.HudaAsync(), id, "رد هدى");
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(khaled));
        Assert.Single(await ToldAsync(await w.HindAsync()));

        foreach (HttpClient reader in new[] { await w.HindAsync(), await w.HudaAsync(), await w.LaylaAsync() })
        {
            JsonElement[] messages = Messages(await ReadConversationAsync(reader, id));
            Assert.Equal(["سؤال خالد", "ملف خالد", "رد هدى"], messages.Select(m => Text(m, "text")));
            Assert.All(messages[..2], m => Assert.Equal(w.KhaledId, m.GetProperty("author").GetProperty("userId").GetGuid()));
            Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(reader, id, Id(Attachments(message)[0]))).StatusCode);
        }
    }
}
