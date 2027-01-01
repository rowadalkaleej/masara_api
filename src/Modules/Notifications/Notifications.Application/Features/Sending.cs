using System.Security.Cryptography;
using System.Text;
using BuildingBlocks.OneTimeCodes;
using BuildingBlocks.Persistence;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Infrastructure.Persistence;
using Notifications.Infrastructure.Sending;
using SharedKernel;
using SharedKernel.People;

namespace Notifications.Application.Features;

/// <summary>
/// Stores the in-app notification of each recipient (in both languages) and sends it on the organization's primary
/// channel (H3) in the recipient's language. A channel failure is recorded on its delivery and never stops the other
/// recipients; a send is tried up to <see cref="Delivery.MaxAttempts"/> times.
/// </summary>
internal sealed partial class NotificationSender(
    NotificationsDbContext db, IParentAccounts accounts, ISettingsReader settings, IGuardianPortal guardianPortal, IEnumerable<IChannelSender> senders,
    TimeProvider clock, IConfiguration cfg, ILogger<NotificationSender> logger) : INotificationSender
{
    private static readonly string DefaultTimeZone =
        new ConfigurationSettings().GetDefinitions().Single(d => d.Key == ConfigurationSettings.TimeZone).DefaultValue.GetString()!;

    public Task SendAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, Guid? studentId, string? link,
        Guid? subjectId = null, bool asGuardians = false, CancellationToken ct = default) =>
        SendAsync(userIds, templateKey, data, studentId, link, subjectId, asGuardians, _ => true, ct);

    public Task SendInAppAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, Guid? studentId, string? link,
        Guid? subjectId = null, bool asGuardians = false, CancellationToken ct = default) =>
        SendAsync(userIds, templateKey, data, studentId, link, subjectId, asGuardians, _ => false, ct);

    public async Task SendNewlyShownAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, Guid studentId,
        Guid branchId, string link, bool unlessUnread = false, CancellationToken ct = default)
    {
        await AmbientTransactions.EnlistAsync(db, ct);
        DateTimeOffset today = await StartOfTodayAsync(branchId, ct);
        if (unlessUnread)
        {
            // One that the closed Guardian portal stopped brought them no link. Once it is open, the next news does.
            bool isClosed = await guardianPortal.IsClosedAsync(ct);
            userIds = await WithoutUnreadAsync(userIds, db.Notifications.Where(n => n.Link == link && n.CreatedAt >= today
                && (isClosed || !db.Deliveries.Any(d => d.NotificationId == n.Id && d.Status == DeliveryStatus.PortalClosed))), ct);
        }

        List<Guid> hadALink = await db.Deliveries.AsNoTracking()
            .Where(d => d.CreatedAt >= today && d.Channel != Channel.InApp && d.Status != DeliveryStatus.Failed && d.Status != DeliveryStatus.PortalClosed)
            .Join(db.Notifications.Where(n => n.StudentId == studentId && userIds.Contains(n.UserId) && NotificationTemplateKeys.NewlyShown.Contains(n.TemplateKey)),
                d => d.NotificationId, n => n.Id, (_, n) => n.UserId)
            .Distinct().ToListAsync(ct);
        await SendAsync(userIds, templateKey, data, studentId, link, null, asGuardians: true, user => !hadALink.Contains(user), ct);
    }

    public async Task SendInAppUnlessUnreadAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, string link,
        Guid? studentId = null, bool asGuardians = false, CancellationToken ct = default)
    {
        // The handler of an event has a transaction. This context joins it by itself only when it saves, and the locks have to last as long.
        await AmbientTransactions.EnlistAsync(db, ct);
        await db.Database.LockManyAsync($"notifications.unread:{templateKey}:{link}", userIds, ct);
        await SendInAppAsync(
            await WithoutUnreadAsync(userIds, db.Notifications.Where(n => n.TemplateKey == templateKey && n.Link == link), ct), templateKey, data, studentId,
            link, asGuardians: asGuardians, ct: ct);
    }

    /// <summary>Those of the users who have none of these that is unread.</summary>
    private static async Task<IReadOnlyCollection<Guid>> WithoutUnreadAsync(
        IReadOnlyCollection<Guid> userIds, IQueryable<Notification> told, CancellationToken ct) =>
        [
            .. userIds.Except(await told.AsNoTracking().Where(n => userIds.Contains(n.UserId)).Where(Notification.IsUnread)
                .Select(n => n.UserId).Distinct().ToListAsync(ct)),
        ];

    /// <summary>Midnight on the clock of the branch. A stored time zone that this host does not know gives the default of the
    /// setting.</summary>
    private async Task<DateTimeOffset> StartOfTodayAsync(Guid branchId, CancellationToken ct)
    {
        TimeZoneInfo zone = TimeZoneInfo.TryFindSystemTimeZoneById(
            await settings.GetEffectiveAsync<string>(ConfigurationSettings.TimeZone, SettingScope.ForBranch(branchId), ct), out TimeZoneInfo? known)
                ? known
                : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);
        DateTime midnight = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).Date;
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }

    private async Task SendAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, Guid? studentId, string? link,
        Guid? subjectId, bool asGuardians, Func<Guid, bool> alsoOutside, CancellationToken ct)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        // An earlier handler of the same event can have sent something. Until this context joins the running transaction it holds the one of that handler, which is
        // over, and cannot read.
        await AmbientTransactions.EnlistAsync(db, ct);
        if (link is not null)
        {
            // Outside the app a path is not enough to open the page.
            data = new Dictionary<string, string>(data) { ["link"] = (cfg["App:WebBaseUrl"] ?? "http://localhost:4200").TrimEnd('/') + link };
        }

        Channel? primary = Enum.TryParse(await settings.GetEffectiveAsync<string>(NotificationsSettings.PrimaryChannel, SettingScope.Global, ct), out Channel c) ? c : null;
        List<Template> templates = await db.Templates.AsNoTracking().Where(t => t.Key == templateKey).ToListAsync(ct);
        if (templates.SingleOrDefault(t => t.Channel == Channel.InApp) is not { } inApp)
        {
            return;
        }

        Template? outside = primary is { } p ? templates.SingleOrDefault(t => t.Channel == p) : null;
        DateTimeOffset now = clock.GetUtcNow();
        List<(Delivery Delivery, Channel Channel)> toSend = [];
        foreach (ParentAccount user in await accounts.GetManyAsync(userIds, ct))
        {
            var notification = Notification.Create(user.Id, templateKey,
                TemplateText.RenderInApp(inApp.TitleAr, data, true), TemplateText.RenderInApp(inApp.TitleEn, data, false),
                TemplateText.RenderInApp(inApp.BodyAr, data, true), TemplateText.RenderInApp(inApp.BodyEn, data, false), link, studentId, subjectId, asGuardians, now);
            db.Notifications.Add(notification);
            var shown = Delivery.Create(notification.Id, Channel.InApp, null,
                TemplateText.Cut(TemplateText.Render(inApp.TitleEn, data, false), Notification.TitleMaxLength),
                TemplateText.Cut(TemplateText.Render(inApp.BodyEn, data, false), Notification.BodyMaxLength), now);
            shown.Sent(null, now);
            db.Deliveries.Add(shown);

            if (outside is not null && alsoOutside(user.Id))
            {
                bool arabic = user.PreferredLanguage is null or "ar";
                string? destination = outside.Channel == Channel.Email ? user.Email : user.Phone;
                var delivery = Delivery.Create(notification.Id, outside.Channel, destination,
                    TemplateText.Render(arabic ? outside.TitleAr : outside.TitleEn, data, arabic),
                    TemplateText.Render(arabic ? outside.BodyAr : outside.BodyEn, data, arabic), now);
                db.Deliveries.Add(delivery);
                toSend.Add((delivery, outside.Channel));
            }
        }

        await db.SaveChangesAsync(ct);
        foreach ((Delivery delivery, Channel channel) in toSend)
        {
            await TrySendAsync(delivery, channel, asGuardians, ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Sends a delivery, retrying up to the attempt limit. Every SMS and email of a notification passes here, also one that is tried again by hand. So
    /// this is where those for a guardian stop while the Guardian portal is closed.</summary>
    public async Task TrySendAsync(Delivery delivery, Channel channel, bool isForGuardian, CancellationToken ct)
    {
        if (isForGuardian && await guardianPortal.IsClosedAsync(ct))
        {
            delivery.SkippedForClosedPortal();
            return;
        }

        if (delivery.Destination is null)
        {
            delivery.Failed("No destination for this channel.");
            return;
        }

        if (senders.FirstOrDefault(s => s.Handles(channel)) is not { } sender)
        {
            delivery.Failed("No sender for this channel.");
            return;
        }

        while (delivery.Status != DeliveryStatus.Sent && delivery.Attempts < Delivery.MaxAttempts)
        {
            try
            {
                delivery.Sent(await sender.SendAsync(channel, delivery.Destination, delivery.Subject, delivery.Body, isPrivate: false, ct), clock.GetUtcNow());
            }
            // A provider that does not answer in time failed, and only a host that stops ends the tries.
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                LogFailed(logger, ex, channel, delivery.Id);
                delivery.Failed(ex.Message);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending {Channel} delivery {DeliveryId} failed")]
    private static partial void LogFailed(ILogger logger, Exception ex, Channel channel, Guid deliveryId);
}

/// <summary>One-time SMS codes (G3, G5): random digits, stored as a hash of phone, purpose and code; limits from
/// the Configuration settings. The SMS goes through the channel adapter (the console until a provider, H1).</summary>
internal sealed class OneTimeCodeService(
    NotificationsDbContext db, ISettingsReader settings, IEnumerable<IChannelSender> senders, TimeProvider clock) : IOneTimeCodeService
{
    public async Task<Result> SendAsync(string phone, OneTimeCodePurpose purpose, CancellationToken ct = default)
    {
        if (PhoneNumbers.Normalize(phone) is not { } e164)
        {
            return NotificationsErrors.PhoneInvalid;
        }

        IReadOnlyDictionary<string, System.Text.Json.JsonElement> values = await settings.GetManyEffectiveAsync(
            [NotificationsSettings.OtpLength, NotificationsSettings.OtpTtlMinutes, NotificationsSettings.OtpPerPhoneLimit], SettingScope.Global, ct);
        int length = values[NotificationsSettings.OtpLength].GetInt32();
        int ttl = values[NotificationsSettings.OtpTtlMinutes].GetInt32();
        int limit = values[NotificationsSettings.OtpPerPhoneLimit].GetInt32();

        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset since = now.AddMinutes(-15);
        if (await db.Codes.CountAsync(c => c.Phone == e164 && c.CreatedAt > since, ct) >= limit)
        {
            return NotificationsErrors.CodeRateLimited;
        }

        string code = RandomNumberGenerator.GetInt32(0, (int)Math.Pow(10, length)).ToString(new string('0', length), System.Globalization.CultureInfo.InvariantCulture);
        string salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        db.Codes.Add(OneTimeCode.Create(e164, (CodePurpose)purpose, salt + ":" + Hash(salt, e164, purpose, code), now, TimeSpan.FromMinutes(ttl)));
        await db.SaveChangesAsync(ct);

        Template? template = await db.Templates.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Key == NotificationTemplateKeys.OneTimeCode && t.Channel == Channel.Sms, ct);
        Dictionary<string, string> data = new() { ["code"] = code, ["minutes"] = ttl.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        string body = template is null ? code : TemplateText.Render(template.BodyAr, data, true) + " / " + TemplateText.Render(template.BodyEn, data, false);
        if (senders.FirstOrDefault(s => s.Handles(Channel.Sms)) is { } sender)
        {
            await sender.SendAsync(Channel.Sms, e164, template?.TitleEn ?? "Code", body, isPrivate: false, ct);
        }

        return Result.Success();
    }

    public async Task<bool> VerifyAsync(string phone, OneTimeCodePurpose purpose, string code, CancellationToken ct = default)
    {
        if (PhoneNumbers.Normalize(phone) is not { } e164 || string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        int maxAttempts = await settings.GetEffectiveAsync<int>(NotificationsSettings.OtpMaxAttempts, SettingScope.Global, ct);
        DateTimeOffset now = clock.GetUtcNow();
        var kind = (CodePurpose)purpose;
        OneTimeCode? latest = await db.Codes.AsNoTracking().Where(c => c.Phone == e164 && c.Purpose == kind)
            .OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync(ct);
        if (latest is null || !latest.IsUsable(now, maxAttempts))
        {
            return false;
        }

        // Review fix M3: the try is counted in one statement that also checks the limit, so tries sent at the same
        // time cannot each count as the first.
        int counted = await db.Codes
            .Where(c => c.Id == latest.Id && c.ConsumedAt == null && c.ExpiresAt > now && c.Attempts < maxAttempts)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.Attempts, c => c.Attempts + 1), ct);
        if (counted == 0 || latest.CodeHash.Split(':') is not [var salt, var hash]
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(Hash(salt, e164, purpose, code.Trim()))))
        {
            return false;
        }

        // A right code is used up once, even when two requests carry it.
        return await db.Codes.Where(c => c.Id == latest.Id && c.ConsumedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.ConsumedAt, now), ct) == 1;
    }

    // Salted per code (review fix M3), so a copy of the table does not give the codes away at a glance.
    private static string Hash(string salt, string phone, OneTimeCodePurpose purpose, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}|{phone}|{(int)purpose}|{code}")));
}
