using System.Net;
using System.Text.Json;
using Conversations.Contracts;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>Files on messages: which are accepted, from whom, how large, and who opens them.</summary>
public sealed class AttachmentTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task AnImageAPdfAnAudioAndAVideo_AreAccepted_FromGuardianSupervisorAndHeadSupervisor()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient hind = await w.HindAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        foreach (HttpClient author in new[] { await w.KhaledAsync(), await w.HudaAsync(), await w.LaylaAsync() })
        {
            foreach ((TestFile file, string kind, string contentType) in TestFile.OneOfEach())
            {
                JsonElement written = await WriteWithFilesAsync(author, question, "مرفق", [file]);
                JsonElement read = await ReadMessageAsync(hind, question, Id(written));

                foreach (JsonElement message in new[] { written, read })
                {
                    Assert.Equal("مرفق", Text(message, "text"));
                    JsonElement attachment = Assert.Single(Attachments(message));
                    Assert.Equal(file.Name, Text(attachment, "fileName"));
                    Assert.Equal(contentType, Text(attachment, "contentType"));
                    Assert.Equal(kind, Text(attachment, "kind"));
                    Assert.Equal(file.Content.Length, attachment.GetProperty("size").GetInt64());
                }

                HttpResponseMessage opened = await OpenFileAsync(hind, question, Id(Attachments(read)[0]));
                Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
                Assert.Equal(contentType, opened.Content.Headers.ContentType!.MediaType);
                Assert.Equal(file.Name, opened.Content.Headers.ContentDisposition!.FileNameStar);
                Assert.Equal(file.Content, await opened.Content.ReadAsByteArrayAsync());
            }
        }
    }

    [Fact]
    public async Task AMessage_MayHaveSeveralFilesAndNoText_AndCountsAsAMessage()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        JsonElement written = await WriteWithFilesAsync(await w.HudaAsync(), question, null, [TestFile.Pdf(), TestFile.Image()]);

        JsonElement conversation = await ReadConversationAsync(await w.KhaledAsync(), question);
        JsonElement read = Messages(conversation)[1];
        Assert.Equal(Id(written), Id(read));
        Assert.Equal(string.Empty, Text(read, "text"));
        Assert.Equal(["تقرير.pdf", "واجب.png"], Attachments(read).Select(a => Text(a, "fileName")));
        Assert.Equal("WaitingForGuardian", Text(conversation, "status"));
        Assert.Empty(Attachments(Messages(conversation)[0]));
    }

    [Fact]
    public async Task AMessage_WithNeitherTextNorFiles_IsRefused()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));

        JsonElement refused = await WriteWithFilesAsync(khaled, question, "  ", [], HttpStatusCode.BadRequest);

        JsonElement error = Assert.Single(refused.GetProperty("errors").EnumerateArray());
        Assert.Equal("text", Text(error, "field"));
        Assert.Equal("validation.required", Text(error, "code"));
    }

    [Fact]
    public async Task AQuestion_IsOpenedWithFiles()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        (string, string?)[] fields = [("studentId", w.Student.ToString()), ("title", "الواجبات"), ("message", "مرفق الواجب")];

        JsonElement question = await PostFormAsync(khaled, $"{Conversations}/questions", fields, [TestFile.Image()], HttpStatusCode.Created);

        JsonElement message = Assert.Single(Messages(await ReadConversationAsync(await w.HudaAsync(), Id(question))));
        Assert.Equal("مرفق الواجب", Text(message, "text"));
        Assert.Equal("واجب.png", Text(Assert.Single(Attachments(message)), "fileName"));

        // A refused file opens no question.
        await PostFormAsync(khaled, $"{Conversations}/questions", fields, [TestFile.Of("a.pdf", "MZ"u8)], HttpStatusCode.BadRequest);
        Assert.Single(await MyConversationsAsync(khaled));
    }

    [Fact]
    public async Task AnyOtherKindOfFile_IsRefused_FromBothSides_WhateverItsName()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        foreach (HttpClient author in new[] { await w.KhaledAsync(), await w.HudaAsync() })
        {
            foreach (TestFile file in new[]
            {
                TestFile.Of("report.pdf", "MZ\x90\0\x03\0\0\0"u8), // a Windows program
                TestFile.Of("photo.png", "<script>alert(1)</script>"u8),
                TestFile.Of("letter.docx", "PK\x03\x04"u8),
                TestFile.Of("photo.mp4", "\0\0\0\u0018ftypheic\0\0\0\0mif1heic"u8), // an image in a video's container
                TestFile.Of("notes.txt", "notes"u8),
                new TestFile("empty.pdf", []),
            })
            {
                // One good file does not carry a bad one in.
                JsonElement refused = await WriteWithFilesAsync(author, question, "مرفق", [TestFile.Pdf(), file], HttpStatusCode.BadRequest);
                Assert.Equal("conversations.attachments.type", Text(refused, "code"));
            }
        }

        Assert.Single(Messages(await ReadConversationAsync(await w.KhaledAsync(), question)));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from conversations.attachments"));
    }

    [Fact]
    public async Task AFileOverTheLimitOfItsKind_IsRefused_FromBothSides()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        TestFile[] tooLarge = TestFile.OneByteTooLarge();

        foreach (HttpClient author in new[] { await w.KhaledAsync(), await w.HudaAsync() })
        {
            foreach (TestFile file in tooLarge)
            {
                JsonElement refused = await WriteWithFilesAsync(author, question, "مرفق", [file], HttpStatusCode.BadRequest);
                Assert.Equal("conversations.attachments.too_large", Text(refused, "code"));
                Assert.Equal(file.Content.Length - 1, refused.GetProperty("maxBytes").GetInt64());
            }

            // Exactly at the limit is accepted.
            await WriteWithFilesAsync(author, question, null, [new TestFile("صورة.png", tooLarge[0].Content[..^1])]);
        }

        Assert.Equal(3, Messages(await ReadConversationAsync(await w.KhaledAsync(), question)).Length);
    }

    [Fact]
    public async Task AMessage_HasAtMostTheAllowedNumberOfFiles()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        foreach (HttpClient author in new[] { await w.KhaledAsync(), await w.HudaAsync() })
        {
            JsonElement refused = await WriteWithFilesAsync(author, question, "مرفقات", [.. Enumerable.Repeat(TestFile.Pdf(), AttachmentLimits.MaxFilesPerMessage + 1)], HttpStatusCode.BadRequest);
            JsonElement error = Assert.Single(refused.GetProperty("errors").EnumerateArray());
            Assert.Equal("files", Text(error, "field"));
            Assert.Equal("conversations.attachments.too_many", Text(error, "code"));

            Assert.Equal(AttachmentLimits.MaxFilesPerMessage, Attachments(await WriteWithFilesAsync(author, question, "مرفقات",
                [.. Enumerable.Repeat(TestFile.Pdf(), AttachmentLimits.MaxFilesPerMessage)])).Length);
        }
    }

    [Fact]
    public async Task AFileIsNamedAfterWhatItIs_NotWhatItClaims()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));

        JsonElement written = await WriteWithFilesAsync(khaled, question, null,
        [
            TestFile.Pdf() with { Name = "../../report.html" },
            TestFile.Of("photo.JPEG", [0xFF, 0xD8, 0xFF, 0xE0]),
            // The same container holds sound or a film; the name settles which.
            TestFile.Video() with { Name = "voice.m4a" },
            // Characters nobody sees, one of which turns the rest of the name around.
            TestFile.Pdf() with { Name = "re\u202Eport\u200B\u2066.pdf\u200F" },
        ]);

        Assert.Equal([("report.html.pdf", "Pdf"), ("photo.JPEG", "Image"), ("voice.m4a", "Audio"), ("report.pdf", "Pdf")],
            Attachments(written).Select(a => (Text(a, "fileName")!, Text(a, "kind")!)));
    }

    [Fact]
    public async Task OnlyThoseWhoReadTheConversation_OpenItsFiles()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid file = Id(Attachments(await WriteWithFilesAsync(khaled, question, null, [TestFile.Pdf()]))[0]);

        foreach (HttpClient reader in new[]
        {
            khaled, await w.HindAsync(), await w.HudaAsync(), await w.OmarAsync(), await w.LaylaAsync(), await w.SaraAsync(), await w.NoraAsync(),
        })
        {
            Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(reader, question, file)).StatusCode);
        }

        foreach (HttpClient outsider in new[]
        {
            await w.ReemAsync(), await w.MaryamAsync(), await w.ManalAsync(), await w.CareTeamMemberAsync(), await w.YaraAsync(),
            await w.PlatformAdministratorAsync(),
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await OpenFileAsync(outsider, question, file)).StatusCode);
            await WriteWithFilesAsync(outsider, question, null, [TestFile.Pdf()], HttpStatusCode.NotFound);
        }

        // Reading another conversation does not open this one's files.
        Guid marysQuestion = Id(await OpenQuestionAsync(await w.MaryamAsync(), w.OtherStudent));
        Assert.Equal(HttpStatusCode.NotFound, (await OpenFileAsync(await w.MaryamAsync(), marysQuestion, file)).StatusCode);

        using HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await OpenFileAsync(anonymous, question, file)).StatusCode);
    }

    [Fact]
    public async Task AGuardiansFile_StaysInTheConversation_AndIsNotAmongTheStudentsFiles()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        const string name = "only-in-the-conversation.png";
        Guid file = Id(Attachments(await WriteWithFilesAsync(khaled, question, null, [TestFile.Image() with { Name = name }]))[0]);

        foreach ((HttpClient client, string url) in new[]
        {
            (ahmed, $"/api/v1/students/{w.Student}"),
            (ahmed, $"/api/v1/students/{w.Student}/previous-schools"),
            (ahmed, $"/api/v1/students/{w.Student}/parents"),
            (ahmed, $"/api/v1/students/{w.Student}/relations"),
            (ahmed, $"/api/v1/students/{w.Student}/enrolments"),
            (khaled, $"/api/v1/students/my-children/{w.Student}"),
        })
        {
            string body = (await SchoolWorld.SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK)).GetRawText();
            Assert.DoesNotContain(name, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(file.ToString(), body, StringComparison.OrdinalIgnoreCase);
        }

        // The one file a student has of their own, the photo, is still missing.
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"/api/v1/students/{w.Student}/photo", null, HttpStatusCode.NotFound);
        await SchoolWorld.SendAsync(khaled, HttpMethod.Get, $"/api/v1/students/my-children/{w.Student}/photo", null, HttpStatusCode.NotFound);
    }
}
