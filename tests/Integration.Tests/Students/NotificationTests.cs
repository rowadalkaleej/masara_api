using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Students plan ST6 (notifications.md): parents are told about actions in-app and on the primary channel
/// (written to the console until a provider, H1), sign in with an SMS code (G5), change their phone with a code, and a
/// student's ID changes only with the code sent to the primary guardian (G3, H4). All values are made up.</summary>
public sealed class NotificationTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private const string Auth = "/api/v1/identity/auth";

    private async Task<JsonElement> WaitForNotificationsAsync(HttpClient client, int atLeast)
    {
        for (int i = 0; i < 20; i++)
        {
            await Factory.ProcessOutboxAsync();
            JsonElement mine = await (await client.GetAsync(TestApi.Url("/api/v1/notifications/me"))).ReadAsync<JsonElement>();
            if (mine.GetProperty("page").GetProperty("totalCount").GetInt32() >= atLeast)
            {
                return mine;
            }

            await Task.Delay(100);
        }

        throw new InvalidOperationException("The notifications did not arrive.");
    }

    private HttpClient Bearer(JsonElement session)
    {
        HttpClient client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        return client;
    }

    private async Task<HttpClient> SignInWithCodeAsync(string phone, string lastTwo)
    {
        HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/code"), new { phone })).StatusCode);
        string code = await Factory.Console.WaitForCodeAsync(lastTwo);
        HttpResponseMessage login = await anonymous.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/verify"), new { phone, code });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return Bearer(await login.ReadAsync<JsonElement>());
    }

    [Fact]
    public async Task ParentSignsInWithACode_AndIsToldAboutTheChild()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1500000001"))).GetProperty("id").GetGuid();
        await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000301", "0505550301", "p301@parents.test"), link = new { relation = "Father", hasAccess = true } });

        // A wrong code fails; an unknown phone and a staff member's phone get no code, and the answer is the same.
        HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/verify"), new { phone = "0505550301", code = "000000" })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/code"), new { phone = "0509999999" })).StatusCode);
        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains("99 |", StringComparison.Ordinal));

        using HttpClient parent = await SignInWithCodeAsync("+966505550301", "01");

        // The welcome arrived in-app, and on SMS (the console) with the phone masked.
        JsonElement mine = await WaitForNotificationsAsync(parent, 1);
        JsonElement welcome = mine.GetProperty("page").GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("templateKey").GetString() == "students.parent_linked");
        // In the app the name is marked, for a screen reader. Nothing that is sent or logged has a mark.
        Assert.Matches("\u2068[^\u2069]*خالد[^\u2069]*\u2069", welcome.GetProperty("bodyAr").GetString());
        Assert.Matches("\u2068[^\u2069]+\u2069", welcome.GetProperty("bodyEn").GetString());
        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains('\u2068', StringComparison.Ordinal) || l.Contains('\u2069', StringComparison.Ordinal));
        Assert.Equal(0L, await Factory.ScalarAsync<long>(
            "SELECT count(*) FROM notifications.deliveries WHERE concat(\"Subject\", \"Body\") ~ '[\u2068\u2069]'"));
        Assert.Contains(Factory.Console.Lines, l => l.Contains("Sms to +9665******01", StringComparison.Ordinal) && l.Contains("مسارة", StringComparison.Ordinal));
        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains("+966505550301", StringComparison.Ordinal));

        // A change to the file is told too, naming the part, not the values.
        int before = mine.GetProperty("page").GetProperty("totalCount").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/status"), new { status = "Active" })).StatusCode);
        mine = await WaitForNotificationsAsync(parent, before + 1);
        Assert.Equal("students.file_changed", mine.GetProperty("page").GetProperty("items")[0].GetProperty("templateKey").GetString());
        Assert.Equal(before + 1, mine.GetProperty("unreadCount").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await parent.PostAsync(TestApi.Url("/api/v1/notifications/me/read-all"), null)).StatusCode);
        Assert.Equal(0, (await WaitForNotificationsAsync(parent, before + 1)).GetProperty("unreadCount").GetInt32());

        // The delivery log shows the SMS rows, masked, to holders of the permission only.
        using HttpClient ahmed = await AhmedAsync();
        JsonElement deliveries = await (await ahmed.GetAsync(TestApi.Url("/api/v1/notifications/deliveries?channel=Sms"))).ReadAsync<JsonElement>();
        Assert.All(deliveries.GetProperty("items").EnumerateArray(), d =>
        {
            Assert.Equal("Sent", d.GetProperty("status").GetString());
            Assert.Contains("*", d.GetProperty("destination").GetString() ?? string.Empty, StringComparison.Ordinal);
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.GetAsync(TestApi.Url("/api/v1/notifications/deliveries"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ahmed.GetAsync(TestApi.Url("/api/v1/notifications/templates"))).StatusCode);

        // The parent changes the phone only with the code sent to the new one.
        Assert.Equal("identity.me.phone_change_needs_code",
            await (await parent.PutAsJsonAsync(TestApi.Url("/api/v1/identity/me"), new { fullName = "خالد", phoneNumber = "0505550302" })).CodeAsync());
        Assert.Equal(HttpStatusCode.Accepted, (await parent.PostAsJsonAsync(TestApi.Url("/api/v1/identity/me/phone/code"), new { phone = "0505550302" })).StatusCode);
        string code = await Factory.Console.WaitForCodeAsync("02");
        Assert.Equal("identity.me.code_invalid",
            await (await parent.PutAsJsonAsync(TestApi.Url("/api/v1/identity/me/phone"), new { phone = "0505550302", code = "111111" == code ? "222222" : "111111" })).CodeAsync());
        JsonElement contact = await (await parent.PutAsJsonAsync(TestApi.Url("/api/v1/identity/me/phone"), new { phone = "0505550302", code })).ReadAsync<JsonElement>();
        Assert.Equal("+966505550302", contact.GetProperty("phone").GetString());
    }

    [Fact]
    public async Task StudentId_ChangesOnlyWithTheCodeSentToThePrimaryGuardian()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1500000002"))).GetProperty("id").GetGuid();

        Assert.Equal("students.students.no_primary_phone",
            await (await sara.PostAsync(TestApi.Url($"{Students}/{student}/id-number/code"), null)).CodeAsync());
        await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000302", "0505550303", "p302@parents.test"), link = new { relation = "Father", hasAccess = true } });

        JsonElement sent = await (await sara.PostAsync(TestApi.Url($"{Students}/{student}/id-number/code"), null)).ReadAsync<JsonElement>();
        Assert.Equal("+9665******03", sent.GetProperty("phone").GetString());
        string code = await Factory.Console.WaitForCodeAsync("03");

        HttpResponseMessage wrong = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/id-number"),
            new { idType = "NationalId", idNumber = "1500000099", code = code == "123456" ? "654321" : "123456" });
        Assert.Equal("students.students.code_invalid", await wrong.CodeAsync());

        JsonElement changed = await (await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/id-number"),
            new { idType = "NationalId", idNumber = "1500000099", code })).ReadAsync<JsonElement>();
        Assert.Equal("RA1500000099", changed.GetProperty("studentNumber").GetString());

        // A code is used once.
        HttpResponseMessage again = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/id-number"),
            new { idType = "NationalId", idNumber = "1500000098", code });
        Assert.Equal("students.students.code_invalid", await again.CodeAsync());

        // Without students.id_number.change the student does not exist for the caller.
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.PostAsync(TestApi.Url($"{Students}/{student}/id-number/code"), null)).StatusCode);
    }

    [Fact]
    public async Task RegisteredWithItsGuardian_TheGuardianIsInvitedAndTold_AndTheLastGuardianStays()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);

        // Review fix: registering with the guardian in one request, the registration message reaches the guardian,
        // and the new parent gets the invitation on the primary channel (SMS) as well as in-app.
        Guid student = (await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, saudi, "1500000004")).GetProperty("id").GetGuid();
        using HttpClient parent = await SignInWithCodeAsync("0580000004", "04");
        JsonElement mine = await WaitForNotificationsAsync(parent, 3);
        string[] keys = [.. mine.GetProperty("page").GetProperty("items").EnumerateArray().Select(i => i.GetProperty("templateKey").GetString()!)];
        Assert.Contains("students.registered", keys);
        Assert.Contains("students.parent_linked", keys);
        Assert.Contains("parents.invited", keys);
        Assert.Contains(Factory.Console.Lines, l => l.Contains("Sms to +9665******04", StringComparison.Ordinal) && l.Contains("حساب ولي أمر", StringComparison.Ordinal));

        // The only guardian of an applicant cannot be removed (S-AC-17).
        Guid father = (await (await sara.GetAsync(TestApi.Url($"{Students}/{student}/parents"))).ReadAsync<JsonElement>())[0].GetProperty("userId").GetGuid();
        HttpResponseMessage removed = await sara.DeleteAsync(TestApi.Url($"{Students}/{student}/parents/{father}"));
        Assert.Equal(HttpStatusCode.Conflict, removed.StatusCode);
        Assert.Equal("students.guardians.required", await removed.CodeAsync());

        // With the primary channel set to email, the next message goes by email, not SMS (H3).
        using HttpClient ahmed = await AhmedAsync();
        await PutSettingAsync(ahmed, "Email");
        try
        {
            int before = mine.GetProperty("page").GetProperty("totalCount").GetInt32();
            Assert.Equal(HttpStatusCode.OK, (await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/status"), new { status = "Active" })).StatusCode);
            await WaitForNotificationsAsync(parent, before + 1);
            Assert.Contains(Factory.Console.Lines, l => l.Contains("Email to g***@parents.test", StringComparison.Ordinal)
                && l.Contains("تحديث ملف الطالب", StringComparison.Ordinal));
        }
        finally
        {
            await PutSettingAsync(ahmed, "Sms");
        }
    }

    [Fact]
    public async Task AnExpiredSignInCode_IsRefused()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, saudi, "1500000005");

        HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/code"), new { phone = "0580000005" })).StatusCode);
        string code = await Factory.Console.WaitForCodeAsync("05");
        Factory.Clock.Advance(TimeSpan.FromMinutes(6));
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await anonymous.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/verify"), new { phone = "0580000005", code })).StatusCode);
        }
        finally
        {
            Factory.Clock.Reset();
        }
    }

    private static async Task PutSettingAsync(HttpClient client, string channel)
    {
        HttpResponseMessage response = await client.PutAsJsonAsync(TestApi.Url("/api/v1/configuration/settings/notifications.primaryChannel/global"), new { value = channel });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }
}
