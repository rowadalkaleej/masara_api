using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>What the tests of the teachers of a student's group share: Salem is in the group 1A in Riyadh, and Noura teaches it Math. She is
/// not on his care team.</summary>
public abstract class ClassTestBase(ApiFactory factory) : IepServiceTestBase(factory)
{
    protected const string ClassKey = "iep.class_accommodations";
    protected const string MyClasses = "/api/v1/iep/accommodations/mine";
    protected const string Seen = $"{MyClasses}/seen";

    internal async Task<ClassWorld> ClassWorldAsync(SectionWorld w)
    {
        SchoolWorld school = await SchoolWorld.CreateAsync(w.Ahmed, Riyadh, Jeddah);
        Guid enrolment = Id(await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created));
        await TeachAsync(w, school, Riyadh, school.Noura, new { kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA });
        return new ClassWorld(school, enrolment, await school.NouraAsync(Factory, Riyadh));
    }

    /// <summary>What someone teaches, as the lead.</summary>
    /// <param name="what">The kind, and the grade subject, the group and the terms it has.</param>
    internal static async Task<Guid> TeachAsync(SectionWorld w, SchoolWorld school, Guid branch, Guid user, object what)
    {
        JsonObject body = JsonSerializer.SerializeToNode(what)!.AsObject();
        (body["userId"], body["academicYearId"], body["role"]) = (user, school.Year, "Lead");
        return Id((await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/education/branches/{branch}/assignments", body, HttpStatusCode.Created))
            .GetProperty("assignment"));
    }

    /// <summary>A teacher who may teach Math and Science in Grade 1, signed in.</summary>
    internal async Task<(HttpClient Client, Guid Id)> TeacherAsync(SectionWorld w, SchoolWorld school, string name, Guid branch)
    {
        Guid user = await CreateUserAsync(w.Ahmed, name, Teacher, branch);
        await SendAsync(w.Ahmed, HttpMethod.Put, $"/api/v1/education/branches/{branch}/teachers/{user}/specialization",
            new { subjectIds = new[] { school.Math, school.Science }, gradeIds = new[] { school.G1 } }, HttpStatusCode.OK);
        return (await SignInNewUserAsync(name, branch), user);
    }

    internal static Task MoveToGroupAsync(SectionWorld w, ClassWorld c, Guid group) =>
        SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/enrolments/{c.Enrolment}/move", new { groupId = group }, HttpStatusCode.OK);

    internal Task TransferToJeddahAsync(SectionWorld w, ClassWorld c) =>
        SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/transfer",
            new { toBranchId = Jeddah, gradeId = c.School.G1, groupId = c.School.GroupJ }, HttpStatusCode.OK);

    protected static string ClassUrl(Guid student) => $"/api/v1/iep/students/{student}/accommodations";

    protected static object ForAll(Guid accommodationId, string? note = null) => new { accommodationId, forAllSubjects = true, note };

    protected static JsonElement[] InClass(JsonElement view) => [.. view.GetProperty("accommodations").EnumerateArray()];

    /// <summary>The codes with their marks, on a line.</summary>
    protected static string Marked(JsonElement view) =>
        string.Join(' ', InClass(view).Select(a => $"{Text(a.GetProperty("accommodation"), "code")}:{Text(a, "mark")}"));

    protected static async Task AssertNoViewAsync(HttpClient client, Guid student)
    {
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, client.GetAsync(TestApi.Url(ClassUrl(student))));
        Assert.Empty(await ListAsync(client, MyClasses));
    }
}

internal sealed record ClassWorld(SchoolWorld School, Guid Enrolment, HttpClient Noura) : IDisposable
{
    public void Dispose() => Noura.Dispose();
}
