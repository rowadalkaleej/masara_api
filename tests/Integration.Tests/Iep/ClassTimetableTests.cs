using System.Net;
using System.Text.Json;
using BuildingBlocks.Files;
using Integration.Tests.Diagnosis;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the timetable of the regular class, a file by the rules of the files of a diagnosis.</summary>
public sealed class ClassTimetableTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string NoTimetable = "iep.class_timetable.not_found";

    [Fact]
    public async Task WhoReadsTheIep_OpensTheTimetable_AndEachOpeningIsLoggedForTheSupervisors()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient outsider = await StaffAsync(w.Ahmed, "outsider", Teacher, Riyadh);
        JsonElement iep = await DraftAsync(w);
        Assert.True(IsNull(iep, "classTimetable"));

        JsonElement read = await ReadAsync(TryAttachAsync(w.Huda, iep, "class 3.pdf", version: Version(iep)));

        JsonElement timetable = read.GetProperty("classTimetable");
        Assert.Equal(("class 3.pdf", "application/pdf", Pdf.Length, "huda"),
            (Text(timetable, "fileName"), Text(timetable, "contentType"), Number(timetable, "sizeBytes"), NameOf(timetable.GetProperty("attachedBy"))));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("ClassTimetableAttached", Text(line, "kind"));
        Assert.Equal([("classTimetable", null, "class 3.pdf")], ChangesOf(line));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Mohamed, ServiceEditedKey));

        foreach (HttpClient reader in new[] { w.Huda, w.Layla, w.Mohamed, sara, w.Ahmed })
        {
            using HttpResponseMessage opened = await OpenAsync(reader, iep, Id(timetable));
            Assert.Equal((HttpStatusCode.OK, "application/pdf"), (opened.StatusCode, opened.Content.Headers.ContentType?.MediaType));
            Assert.Equal(Pdf, await opened.Content.ReadAsByteArrayAsync());
            Assert.True(opened.Headers.CacheControl is { Private: true, NoCache: true });
        }

        foreach (HttpClient stranger in new[] { w.Omar, outsider })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, OpenAsync(stranger, iep, Id(timetable)));
        }

        JsonElement[] openings = await ListAsync(w.Layla, OpeningsOf(iep, Id(timetable)));
        Assert.Equal(5, openings.Length);
        Assert.Equal(["huda", "layla"], openings.TakeLast(2).Reverse().Select(o => NameOf(o.GetProperty("openedBy"))));
        foreach (HttpClient reader in new[] { w.Mohamed, sara, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoTimetable, reader.GetAsync(TestApi.Url(OpeningsOf(iep, Id(timetable)))));
        }
    }

    [Fact]
    public async Task TheFile_IsAPdfOrAnImage_OfAtMostTenMegabytes()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        byte[] large = new byte[10 * 1024 * 1024 + 1];
        Pdf.CopyTo(large, 0);

        await AssertInvalidAsync(TryAttachAsync(w.Huda, iep, "empty.pdf", []), "file");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.class_timetable.file_too_large", TryAttachAsync(w.Huda, iep, "large.pdf", large));

        // The type is read from the content, whatever the name.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.class_timetable.file_type",
            TryAttachAsync(w.Huda, iep, "timetable.pdf", "MZ no pdf at all"u8.ToArray()));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.class_timetable.file_type", TryAttachAsync(w.Huda, iep, "timetable.xlsx", Workbook()));
        JsonElement read = await ReadAsync(TryAttachAsync(w.Huda, iep, "scan", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0, 0, 0, 0, 0]));

        Assert.Equal("image/png", Text(read.GetProperty("classTimetable"), "contentType"));
        Assert.Equal(2, (await HistoryAsync(w.Huda, iep)).Length);
    }

    [Fact]
    public async Task AReplacedTimetable_StaysAsHistory_ThatOnlySupervisorsSeeAndOpen()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");
        Guid first = Id((await ReadAsync(TryAttachAsync(w.Huda, iep, "first.pdf", "%PDF-1.7 first"u8.ToArray()))).GetProperty("classTimetable"));
        Guid second = Id((await ReadAsync(TryAttachAsync(w.Layla, iep, "second.pdf"))).GetProperty("classTimetable"));

        // Also once the IEP is closed. Then no other file is attached.
        await SetStatusAsync(Id(iep), "Completed");
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryAttachAsync(w.Huda, iep, "third.pdf"));

        JsonElement read = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal(second, Id(read.GetProperty("classTimetable")));
        JsonElement earlier = Assert.Single(read.GetProperty("earlierClassTimetables").EnumerateArray());
        Assert.Equal((first, "first.pdf"), (Id(earlier), Text(earlier, "fileName")));
        AssertNow(earlier, "replacedAt");
        using (HttpResponseMessage opened = await OpenAsync(w.Huda, iep, first))
        {
            Assert.Equal("%PDF-1.7 first", await opened.Content.ReadAsStringAsync());
        }

        Assert.True(IsNull(await OnlyIepAsync(w.Mohamed, w.Student), "earlierClassTimetables"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoTimetable, OpenAsync(w.Mohamed, iep, first));

        // Each file has its own log, and a refusal is not in it.
        Assert.Single(await ListAsync(w.Huda, OpeningsOf(iep, first)));
        Assert.Empty(await ListAsync(w.Huda, OpeningsOf(iep, second)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoTimetable, OpenAsync(w.Huda, iep, Guid.CreateVersion7()));
    }

    [Fact]
    public async Task WhatCannotBeLoggedOrFound_IsNotServed_NorLogged()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Guid timetable = Id((await ReadAsync(TryAttachAsync(w.Huda, iep))).GetProperty("classTimetable"));

        await WhileNoRowCanBeAddedAsync("iep_class_timetable_openings", async () =>
        {
            using HttpResponseMessage failed = await OpenAsync(w.Huda, iep, timetable);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.DoesNotContain("%PDF", await failed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }, "iep");

        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IFileStorage>().DeleteAsync(
                await Factory.ScalarAsync<string>("select \"StorageKey\" from iep.iep_class_timetables"));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NoTimetable, OpenAsync(w.Huda, iep, timetable));
        Assert.Empty(await ListAsync(w.Huda, OpeningsOf(iep, timetable)));
    }

    [Fact]
    public async Task OnlyASupervisorAttachesIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await DraftAsync(w);

        foreach (HttpClient reader in new[] { w.Mohamed, sara, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryAttachAsync(reader, iep));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryAttachAsync(w.Omar, iep));
        await ReadAsync(TryAttachAsync(w.Layla, iep, version: Version(iep)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryAttachAsync(w.Huda, iep, version: Version(iep)));
    }

    private static async Task<HttpResponseMessage> TryAttachAsync(
        HttpClient client, JsonElement iep, string fileName = "timetable.pdf", byte[]? content = null, uint? version = null)
    {
        using MultipartFormDataContent form = new() { { new ByteArrayContent(content ?? Pdf), "file", fileName } };
        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{IepUrl(Id(iep))}/class-timetable")) { Content = form };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await client.SendAsync(request);
    }

    private static string TimetableUrl(JsonElement iep, Guid timetable) => $"{IepUrl(Id(iep))}/class-timetables/{timetable}";

    private static string OpeningsOf(JsonElement iep, Guid timetable) => $"{TimetableUrl(iep, timetable)}/openings";

    private static Task<HttpResponseMessage> OpenAsync(HttpClient client, JsonElement iep, Guid timetable) =>
        client.GetAsync(TestApi.Url($"{TimetableUrl(iep, timetable)}/file"));
}
