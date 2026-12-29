using System.Net;
using System.Text.Json;
using BuildingBlocks;
using Integration.Tests.Conversations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts;
using Npgsql;

namespace Integration.Tests.Students;

/// <summary>Whoever manages the message templates changes their texts. Nobody switches one off.</summary>
public sealed class TemplateChangeTests(ApiFactory factory) : ConversationTestBase(factory)
{
    private const string Templates = "/api/v1/notifications/templates";
    private const string BeforeEveryTemplateSends = "20261228183508_NotificationsForGuardians";
    private const string BeforeTheFileIsHidden = "20261229053947_EveryTemplateSends";
    private const string BeforeTheLinkAlone = "20261229062116_AcceptedRemovalHidesTheFile";

    [Fact]
    public async Task ATemplate_TakesNewTexts_AndIsSentWhateverElseTheRequestSays()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        JsonElement template = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, Templates, null, HttpStatusCode.OK)).EnumerateArray()
            .Single(t => Text(t, "key") == MessagePosted && Text(t, "channel") == "InApp");
        Assert.False(template.TryGetProperty("isActive", out _));

        JsonElement changed = await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Templates}/{Id(template)}",
            new { titleAr = "نصنا", titleEn = "Our title", bodyAr = "نص المدرسة", bodyEn = "Our words", isActive = false }, HttpStatusCode.OK);

        Assert.Equal("نص المدرسة", Text(changed, "bodyAr"));
        Assert.False(changed.TryGetProperty("isActive", out _));
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), question, "رد");
        await Factory.ProcessOutboxAsync();
        Assert.Equal("نص المدرسة", Text(Assert.Single(await ToldAsync(await w.KhaledAsync())), "bodyAr"));
    }

    /// <summary>The migration <c>EveryTemplateSends</c>.</summary>
    [Fact]
    public Task ATemplateThatWasSwitchedOff_SendsAgain_WithItsOwnWords() => UpgradeAsync(BeforeEveryTemplateSends, async (services, notifications, runAsync) =>
    {
        await runAsync("update notifications.templates set \"IsActive\" = false, \"BodyAr\" = 'نصنا' where \"Key\" = 'iep.edited'");

        await notifications.Database.MigrateAsync();

        var ahmed = (Guid)(await runAsync($"select \"Id\" from identity.users where \"NormalizedEmail\" = upper('{ApiFactory.Ahmed}')"))!;
        await services.GetRequiredService<INotificationSender>().SendInAppAsync(
            [ahmed], NotificationTemplateKeys.IepEdited, new Dictionary<string, string>(), studentId: null, link: null);
        Assert.Equal("نصنا", await runAsync($"select \"BodyAr\" from notifications.notifications where \"UserId\" = '{ahmed}'"));
    });

    /// <summary>The migration <c>AcceptedRemovalHidesTheFile</c>.</summary>
    [Fact]
    public Task TheTextOfAnAcceptedRemoval_IsTheNewOne_ButForASchoolsOwnWords() => UpgradeAsync(BeforeTheFileIsHidden, async (_, notifications, runAsync) =>
    {
        const string english = "select \"BodyEn\" from notifications.templates where \"Key\" = 'iep.file_removal_accepted'";
        Assert.EndsWith("The file is gone.", (string)(await runAsync(english))!, StringComparison.Ordinal);
        await runAsync("update notifications.templates set \"BodyAr\" = 'نصنا' where \"Key\" = 'iep.file_removal_accepted'");

        await notifications.Database.MigrateAsync();

        Assert.EndsWith("The file is hidden from the session and kept in its history.", (string)(await runAsync(english))!, StringComparison.Ordinal);
        Assert.Equal("نصنا", await runAsync("select \"BodyAr\" from notifications.templates where \"Key\" = 'iep.file_removal_accepted'"));
    });

    /// <summary>The migration <c>ConversationsSendTheLinkAlone</c>. One text of the school's own keeps the other three of that template.</summary>
    [Fact]
    public Task WhatConversationsSendOutsideTheApp_IsTheLinkAlone_ButForASchoolsOwnWords() => UpgradeAsync(BeforeTheLinkAlone, async (_, notifications, runAsync) =>
    {
        const string outside = "\"Channel\" <> 1";
        const string own = "\"TitleEn\" = 'Our title'";
        Assert.All(await TextsAsync(outside), text => Assert.Contains("{student}", text, StringComparison.Ordinal));
        string[] inApp = await TextsAsync("\"Channel\" = 1");
        await runAsync("update notifications.templates set \"TitleEn\" = 'Our title' where \"Key\" = 'conversations.overdue' and \"Channel\" = 3");
        string[] kept = await TextsAsync(own);

        await notifications.Database.MigrateAsync();

        Assert.Equal(kept, await TextsAsync(own));
        Assert.Equal(Enumerable.Repeat("مسارة|Masara|{link}|{link}", 8), await TextsAsync($"{outside} and not {own}"));
        Assert.Equal(inApp, await TextsAsync("\"Channel\" = 1"));

        async Task<string[]> TextsAsync(string where) => (string[])(await runAsync(
            "select array_agg(concat_ws('|', \"TitleAr\", \"TitleEn\", \"BodyAr\", \"BodyEn\") order by \"Key\", \"Channel\") from notifications.templates "
            + $"where \"Key\" in ('conversations.message_posted', 'conversations.activity_request', 'conversations.overdue') and {where}"))!;
    });

    /// <summary>On a database of the test's own, taken back to this migration.</summary>
    private Task UpgradeAsync(string before, Func<IServiceProvider, DbContext, Func<string, Task<object?>>, Task> test) =>
        Factory.WithOwnDatabaseAsync(async connection =>
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", connection));
            await using AsyncServiceScope services = host.Services.CreateAsyncScope();
            DbContext notifications = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                .Single(c => c.Model.GetDefaultSchema() == "notifications");
            await notifications.GetService<IMigrator>().MigrateAsync(before);
            await test(services.ServiceProvider, notifications, RunAsync);

            async Task<object?> RunAsync(string sql)
            {
                await using NpgsqlConnection open = new(connection);
                await open.OpenAsync();
                await using NpgsqlCommand command = new(sql, open);
                return await command.ExecuteScalarAsync();
            }
        });
}
