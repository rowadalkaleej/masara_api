using System.Net;
using System.Text.Json;

namespace Integration.Tests.Students;

/// <summary>What the tests of the other modules need to suspend a student.</summary>
internal static class Suspending
{
    private const string Students = "/api/v1/students";

    /// <summary>Suspends the student, whom it makes active first.</summary>
    public static async Task SuspendAsync(HttpClient manager, Guid student)
    {
        await SchoolWorld.SendAsync(manager, HttpMethod.Put, $"{Students}/{student}/status", new { status = "Active" }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(manager, HttpMethod.Post, $"{Students}/{student}/suspension", new { reason = "سبب للموظفين فقط" }, HttpStatusCode.OK);
    }

    public static Task LiftAsync(HttpClient manager, Guid student) =>
        SchoolWorld.SendAsync(manager, HttpMethod.Post, $"{Students}/{student}/suspension/lift", null, HttpStatusCode.OK);

    /// <summary>Gives every guardian of the student access to another child too, so that they still sign in while the student is suspended.</summary>
    public static async Task AddBrotherAsync(HttpClient ahmed, Guid branch, Guid student, string idNumber)
    {
        Guid brother = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, branch, await StudentFileTests.SaudiAsync(ahmed), idNumber)).GetProperty("id").GetGuid();
        JsonElement guardians = await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"{Students}/{student}/parents", null, HttpStatusCode.OK);
        foreach (JsonElement guardian in guardians.EnumerateArray())
        {
            await FamilyTests.AddGuardianAsync(ahmed, brother,
                new { userId = guardian.GetProperty("userId").GetGuid(), link = new { relation = "Uncle", hasAccess = true } });
        }
    }
}
