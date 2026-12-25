using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace Integration.Tests.SpecialEducation;

/// <summary>A checklist is saved or loaded only over what was read, whatever the order in which the changes to its entries
/// started and were committed.</summary>
public sealed class ChecklistStampTests(ApiFactory factory) : ChecklistLoadTestBase(factory)
{
    [Fact]
    public async Task AChangeThatStartedBeforeTheRead_AndWasCommittedAfterIt_IsNotOverwritten()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid checklist = Id(await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, Item(place, "Points"), Item(place, "Waves")), HttpStatusCode.Created));
        JsonElement[] items = ItemsOf(await GetAsync(layla, $"{Checklists}/{checklist}"));

        // Someone starts to change the first item, and is not done yet.
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlTransaction older = await connection.BeginTransactionAsync();
        await using NpgsqlCommand change = new("""update catalog.definitions set "NameEn" = 'Points far' where "Id" = @id""", connection, older);
        change.Parameters.AddWithValue("id", Id(items[0]));
        Assert.Equal(1, await change.ExecuteNonQueryAsync());

        // Meanwhile the second one is changed, in a later transaction, and then the checklist is read.
        await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{Id(items[1])}", new
        {
            nameAr = "نص Waves", nameEn = "Waves twice", parentId = place.SkillArea, attributes = new { type = "YesNo", discipline = place.Discipline },
        }, HttpStatusCode.OK);
        string read = await TagAsync(layla, checklist);
        await older.CommitAsync();

        string now = await TagAsync(layla, checklist);
        Assert.NotEqual(read, now);
        CheckItem[] edited = [Item(place, "Points") with { Id = Id(items[0]) }, Item(place, "Waves") with { Id = Id(items[1]) }];
        Assert.Equal(HttpStatusCode.Conflict, await PutAsync(layla, checklist, place, edited, read));
        Assert.Equal(HttpStatusCode.Conflict, await LoadAsync(layla, checklist, place, read));
        Assert.Equal(["Points far", "Waves twice"], Names(await GetAsync(layla, $"{Checklists}/{checklist}")));

        Assert.Equal(HttpStatusCode.OK, await PutAsync(layla, checklist, place, edited, now));
        Assert.Equal(HttpStatusCode.OK, await LoadAsync(layla, checklist, place, await TagAsync(layla, checklist)));
    }

    private static async Task<string> TagAsync(HttpClient client, Guid checklist) =>
        (await client.GetAsync(TestApi.Url($"{Checklists}/{checklist}"))).Headers.ETag!.Tag;

    private static async Task<HttpStatusCode> PutAsync(HttpClient client, Guid checklist, Place place, CheckItem[] items, string ifMatch)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{Checklists}/{checklist}")) { Content = JsonContent.Create(Checklist(place, items)) };
        request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(ifMatch));
        return (await client.SendAsync(request)).StatusCode;
    }

    private static async Task<HttpStatusCode> LoadAsync(HttpClient client, Guid checklist, Place place, string ifMatch) =>
        (await UploadAsync(client, $"{Checklists}/{checklist}/load", Fields(place), FileOf(new FileRow("Nods")), ifMatch)).StatusCode;
}
