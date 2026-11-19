using System.Globalization;
using System.Net;
using BuildingBlocks.Email;
using Identity.Domain.Users;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Identity.Infrastructure.Users;

/// <summary>
/// Issues single-use set-password links (invitation and reset) and emails them in the user's language
/// (Arabic unless they chose English). The link opens the web app's reset page; only the token's hash is
/// stored, and earlier unused tokens of the same purpose are spent.
/// </summary>
internal sealed class PasswordLinks(
    IdentityModuleDbContext db,
    IEmailSender email,
    BackgroundEmails background,
    IConfiguration cfg,
    TimeProvider clock)
{
    /// <param name="inBackground">Send after the request has answered (forgot-password, so its timing does
    /// not reveal whether the address exists).</param>
    public async Task IssueAsync(ApplicationUser user, PasswordTokenPurpose purpose, Guid? issuedBy, CancellationToken ct, bool inBackground = false)
    {
        DateTimeOffset now = clock.GetUtcNow();
        List<PasswordResetToken> earlier = await db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.Purpose == purpose && t.UsedAt == null)
            .ToListAsync(ct);
        foreach (PasswordResetToken token in earlier)
        {
            token.MarkUsed(now);
        }

        (string value, byte[] hash) = RefreshTokens.Create();
        db.PasswordResetTokens.Add(PasswordResetToken.Issue(user.Id, purpose, hash, issuedBy, now));

        string baseUrl = (cfg["App:WebBaseUrl"] ?? "http://localhost:4200").TrimEnd('/');
        string link = $"{baseUrl}/auth/reset-password?token={WebUtility.UrlEncode(value)}&purpose={purpose.ToString().ToLowerInvariant()}";
        EmailMessage message = Render(user, purpose, link);
        if (inBackground)
        {
            background.Enqueue(message);
            return;
        }

        await email.SendAsync(message, ct);
    }

    private static EmailMessage Render(ApplicationUser user, PasswordTokenPurpose purpose, string link)
    {
        bool english = string.Equals(user.PreferredLanguage, "en", StringComparison.OrdinalIgnoreCase);
        string name = WebUtility.HtmlEncode(user.FullName);
        string hours = (purpose == PasswordTokenPurpose.Invite
            ? PasswordResetToken.InviteLifetime.TotalHours
            : PasswordResetToken.ResetLifetime.TotalMinutes).ToString(CultureInfo.InvariantCulture);

        (string subject, string greeting, string body, string action, string expiry) = (purpose, english) switch
        {
            (PasswordTokenPurpose.Invite, true) => ("Your Masara account", $"Hello {name},",
                "An account was created for you on Masara. Set your password to sign in.", "Set password", $"The link works for {hours} hours."),
            (PasswordTokenPurpose.Invite, false) => ("حسابك في مسارة", $"مرحبًا {name}،",
                "أُنشئ لك حساب في مسارة. عيّن كلمة المرور لتسجيل الدخول.", "تعيين كلمة المرور", $"الرابط صالح لمدة {hours} ساعة."),
            (_, true) => ("Reset your Masara password", $"Hello {name},",
                "Someone asked to reset your Masara password. If it was not you, ignore this email.", "Reset password", $"The link works for {hours} minutes."),
            _ => ("إعادة تعيين كلمة المرور في مسارة", $"مرحبًا {name}،",
                "طُلبت إعادة تعيين كلمة المرور لحسابك في مسارة. إن لم تكن أنت، فتجاهل هذه الرسالة.", "إعادة تعيين كلمة المرور", $"الرابط صالح لمدة {hours} دقيقة."),
        };

        string dir = english ? "ltr" : "rtl";
        string html = $"""
            <div dir="{dir}" style="font-family:'IBM Plex Sans Arabic',Arial,sans-serif;font-size:14px;color:#1B2F6B">
              <p>{greeting}</p>
              <p>{body}</p>
              <p><a href="{WebUtility.HtmlEncode(link)}" style="background:#264089;color:#fff;padding:8px 16px;border-radius:6px;text-decoration:none">{action}</a></p>
              <p style="color:#667085">{expiry}</p>
            </div>
            """;
        string text = $"{greeting}\n\n{body}\n\n{action}: {link}\n\n{expiry}";
        return new EmailMessage(user.Email!, subject, html, text);
    }
}
