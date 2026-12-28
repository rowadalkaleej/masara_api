using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.EducationalFoundation;

/// <summary>A term keeps its type, Regular or Supplementary, and its place among the other terms while something uses it. Its names, dates and status can change.
/// The enrolments are in <see cref="ConcurrentStudentYearTests"/>.</summary>
public sealed class TermInUseTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";
    private const string InUse = "education.terms.in_use";

    [Fact]
    public async Task ATermThatAGradeSubjectStartsIn_KeepsItsType()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        await AssertRefusedAsync(HttpStatusCode.Conflict, InUse, ChangeAsync(ahmed, w.T1, SchoolWorld.TermBody("T1", -120, -60, "Supplementary")));
    }

    [Fact]
    public async Task ATermThatAnAssignmentStartsIn_KeepsItsType()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Api}/branches/{Riyadh}/assignments",
            new { userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Math, role = "Lead", startTermId = w.T3 }, HttpStatusCode.Created);

        await AssertRefusedAsync(HttpStatusCode.Conflict, InUse, ChangeAsync(ahmed, w.T3, SchoolWorld.TermBody("T3", 70, 200, "Supplementary")));
    }

    [Fact]
    public async Task ATermInUse_ChangesItsNamesDatesAndStatus()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        JsonElement saved = await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Api}/terms/{w.T1}",
            SchoolWorld.TermBody("Autumn", -110, -70, "Regular", "Completed"), HttpStatusCode.OK);

        static string Day(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(("Autumn", "Autumn", Day(-110), Day(-70), "Completed"),
            (Text(saved, "nameAr"), Text(saved, "nameEn"), Text(saved, "startDate"), Text(saved, "endDate"), Text(saved, "status")));
    }

    [Fact]
    public async Task ATermThatNothingUses_ChangesItsType()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        JsonElement saved = await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Api}/terms/{w.T3}",
            SchoolWorld.TermBody("T3", 70, 200, "Supplementary"), HttpStatusCode.OK);

        Assert.Equal("Supplementary", Text(saved, "kind"));
    }

    [Fact]
    public async Task ASupplementaryTermInUse_DoesNotBecomeRegular_WhenItsTypeIsLeftOut()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        // No request leads here: only a regular term can be chosen, and it then keeps its type.
        await Factory.ExecuteAsync("update education.academic_terms set \"Kind\" = 1 where \"Id\" = @term", ("term", w.T1));

        await AssertRefusedAsync(HttpStatusCode.Conflict, InUse, ChangeAsync(ahmed, w.T1, SchoolWorld.TermBody("T1", -120, -60)));
    }

    [Theory]
    [InlineData(5, HttpStatusCode.Conflict)] // past T2 and T3
    [InlineData(2, HttpStatusCode.OK)] // still before both
    public async Task ATermInUse_KeepsItsPlaceInTheOrder(int sequence, HttpStatusCode expected)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        // T1, T3 and T2 have 1, 3 and 4 then: with 2, T1 is still the first.
        await Factory.ExecuteAsync("update education.academic_terms set \"Sequence\" = 4 where \"Id\" = @term", ("term", w.T2));

        HttpResponseMessage response = await ChangeAsync(ahmed, w.T1, SchoolWorld.TermBody("T1", -120, -60, "Regular", sequence: sequence));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task ATermThatNothingUses_MovesPastOthers()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        JsonElement saved = await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Api}/terms/{w.T2}",
            SchoolWorld.TermBody("T2", -50, 60, "Regular", sequence: 4), HttpStatusCode.OK);

        Assert.Equal(4, saved.GetProperty("sequence").GetInt32());
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, Guid term, object body) =>
        client.PutAsJsonAsync(TestApi.Url($"{Api}/terms/{term}"), body);

    private static string? Text(JsonElement of, string name) => of.GetProperty(name).GetString();
}
