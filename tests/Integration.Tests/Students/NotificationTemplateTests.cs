using System.Text.Json;
using Integration.Tests.Acceptance;
using Notifications.Contracts;

namespace Integration.Tests.Students;

/// <summary>
/// Every key of <see cref="NotificationTemplateKeys.All"/> has its seeded templates: in the app alone when it is in
/// <see cref="NotificationTemplateKeys.InAppOnly"/>, else on every channel. A key without a template is never sent, and nothing
/// says so.
/// </summary>
[Trait("Category", "Lists")]
public sealed class NotificationTemplateTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string InApp = "InApp";

    private static readonly string[] EveryChannel = [InApp, "Sms", "WhatsApp", "Email"];

    [Fact]
    public async Task EveryKey_IsSeeded_OnItsChannels()
    {
        using HttpClient ahmed = await AhmedAsync();
        JsonElement templates = await (await ahmed.GetAsync(TestApi.Url("/api/v1/notifications/templates"))).ReadAsync<JsonElement>();
        IEnumerable<(string, string)> seeded = templates.EnumerateArray().Select(t => (t.GetProperty("key").GetString()!, t.GetProperty("channel").GetString()!));

        string[] problems = ProblemsIn(seeded, NotificationTemplateKeys.All, NotificationTemplateKeys.InAppOnly);

        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void AKeyWithOtherTemplates_IsFound()
    {
        (string, string)[] seeded =
        [
            ("everywhere", "InApp"), ("everywhere", "Sms"), ("everywhere", "WhatsApp"), ("everywhere", "Email"),
            ("app", "InApp"),
            ("app-and-sms", "InApp"), ("app-and-sms", "Sms"),
            ("no-email", "InApp"), ("no-email", "Sms"), ("no-email", "WhatsApp"),
            ("unknown", "InApp"),
        ];

        string[] problems = ProblemsIn(seeded, ["everywhere", "app", "app-and-sms", "no-email", "not-seeded"], ["app", "app-and-sms"]);

        Assert.Equal(
            [
                "app-and-sms is seeded on InApp, Sms, but belongs on InApp.",
                "no-email is seeded on InApp, Sms, WhatsApp, but belongs on Email, InApp, Sms, WhatsApp.",
                "not-seeded has no seeded template.",
                "unknown is seeded, but is not in NotificationTemplateKeys.All.",
            ],
            problems);
    }

    private static string[] ProblemsIn(IEnumerable<(string Key, string Channel)> seeded, IReadOnlyList<string> all, IReadOnlyList<string> inAppOnly)
    {
        ILookup<string, string> channels = seeded.ToLookup(t => t.Key, t => t.Channel);
        return
        [
            .. all.Union(channels.Select(c => c.Key)).Order(StringComparer.Ordinal).Select(key =>
            {
                string found = Join(channels[key]);
                string expected = Join(inAppOnly.Contains(key) ? [InApp] : EveryChannel);
                return !all.Contains(key) ? $"{key} is seeded, but is not in NotificationTemplateKeys.All."
                    : found.Length == 0 ? $"{key} has no seeded template."
                    : found != expected ? $"{key} is seeded on {found}, but belongs on {expected}."
                    : null;
            }).OfType<string>(),
        ];
    }

    private static string Join(IEnumerable<string> channels) => string.Join(", ", channels.Order(StringComparer.Ordinal));
}
