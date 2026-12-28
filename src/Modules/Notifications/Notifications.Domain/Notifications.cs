using System.Linq.Expressions;
using SharedKernel;

namespace Notifications.Domain;

internal enum Channel : short
{
    InApp = 1,
    Sms = 2,
    Email = 3,
    WhatsApp = 4,
}

internal enum DeliveryStatus : short
{
    Pending = 1,
    Sent = 2,
    Failed = 3,

    /// <summary>Not sent, and never will be: it was for a guardian while the Guardian portal was closed.</summary>
    PortalClosed = 4,
}

internal enum CodePurpose : short
{
    SignIn = 1,
    PhoneChange = 2,
    StudentIdChange = 3,
}

/// <summary>An in-app notification of one user, kept in both languages.</summary>
internal sealed class Notification
{
    public const int TitleMaxLength = 200;
    public const int BodyMaxLength = 2000;

    /// <summary>What still asks for the user's attention. The index of the unread count has the same condition.</summary>
    public static readonly Expression<Func<Notification, bool>> IsUnread = n => n.ReadAt == null && n.HandledAt == null;

    private Notification()
    {
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string TemplateKey { get; private set; } = string.Empty;
    public string TitleAr { get; private set; } = string.Empty;
    public string TitleEn { get; private set; } = string.Empty;
    public string BodyAr { get; private set; } = string.Empty;
    public string BodyEn { get; private set; } = string.Empty;
    public string? Link { get; private set; }
    public Guid? StudentId { get; private set; }

    /// <summary>The one thing it is about, by its id in the module that sent it. Null when it names none.</summary>
    public Guid? SubjectId { get; private set; }

    /// <summary>Whether the user was told as a guardian of the student. Somebody on the staff can be one too, and is told as either.</summary>
    public bool IsForGuardian { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }

    /// <summary>When somebody dealt with it, so that it does not wait for the user any more. Apart from whether they read
    /// it.</summary>
    public DateTimeOffset? HandledAt { get; private set; }

    public static Notification Create(Guid userId, string templateKey, string titleAr, string titleEn, string bodyAr, string bodyEn, string? link,
        Guid? studentId, Guid? subjectId, bool isForGuardian, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        TemplateKey = templateKey,
        TitleAr = Cut(titleAr, TitleMaxLength),
        TitleEn = Cut(titleEn, TitleMaxLength),
        BodyAr = Cut(bodyAr, BodyMaxLength),
        BodyEn = Cut(bodyEn, BodyMaxLength),
        Link = link,
        StudentId = studentId,
        SubjectId = subjectId,
        IsForGuardian = isForGuardian,
        CreatedAt = now,
    };

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>One sending of a notification on one channel.</summary>
internal sealed class Delivery
{
    public const int MaxAttempts = 3;

    private Delivery()
    {
    }

    public Guid Id { get; private set; }
    public Guid NotificationId { get; private set; }
    public Channel Channel { get; private set; }

    /// <summary>The phone (E.164) or email; masked whenever it is read out.</summary>
    public string? Destination { get; private set; }

    /// <summary>The text sent, in the recipient's language.</summary>
    public string Subject { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public DeliveryStatus Status { get; private set; } = DeliveryStatus.Pending;
    public string? ProviderMessageId { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }

    public static Delivery Create(Guid notificationId, Channel channel, string? destination, string subject, string body, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        NotificationId = notificationId,
        Channel = channel,
        Destination = destination,
        Subject = subject,
        Body = body,
        CreatedAt = now,
    };

    public void Sent(string? providerMessageId, DateTimeOffset now)
    {
        Attempts++;
        Status = DeliveryStatus.Sent;
        ProviderMessageId = providerMessageId;
        LastError = null;
        SentAt = now;
    }

    /// <summary>A manual retry from the delivery log starts a new round of attempts.</summary>
    public void ResetAttempts() => Attempts = 0;

    /// <summary>It is no failure: nobody has to try it again.</summary>
    public void SkippedForClosedPortal()
    {
        Status = DeliveryStatus.PortalClosed;
        LastError = null;
    }

    public void Failed(string error)
    {
        Attempts++;
        Status = DeliveryStatus.Failed;
        LastError = error.Length <= 500 ? error : error[..500];
    }
}

/// <summary>A message template of one event and channel; <c>{placeholders}</c> are filled when sent.</summary>
internal sealed class Template : IAuditable
{
    private Template()
    {
    }

    public Guid Id { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public Channel Channel { get; private set; }
    public string TitleAr { get; private set; } = string.Empty;
    public string TitleEn { get; private set; } = string.Empty;
    public string BodyAr { get; private set; } = string.Empty;
    public string BodyEn { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public uint Version { get; private set; }

    public static Template Create(string key, Channel channel, string titleAr, string titleEn, string bodyAr, string bodyEn) => new()
    {
        Id = Guid.CreateVersion7(),
        Key = key,
        Channel = channel,
        TitleAr = titleAr,
        TitleEn = titleEn,
        BodyAr = bodyAr,
        BodyEn = bodyEn,
    };

    public void Update(string titleAr, string titleEn, string bodyAr, string bodyEn, bool isActive)
    {
        TitleAr = titleAr.Trim();
        TitleEn = titleEn.Trim();
        BodyAr = bodyAr.Trim();
        BodyEn = bodyEn.Trim();
        IsActive = isActive;
    }
}

/// <summary>A one-time code sent by SMS (G3, G5), stored hashed.</summary>
internal sealed class OneTimeCode
{
    private OneTimeCode()
    {
    }

    public Guid Id { get; private set; }
    public string Phone { get; private set; } = string.Empty;
    public CodePurpose Purpose { get; private set; }
    public string CodeHash { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset? ConsumedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static OneTimeCode Create(string phone, CodePurpose purpose, string codeHash, DateTimeOffset now, TimeSpan ttl) => new()
    {
        Id = Guid.CreateVersion7(),
        Phone = phone,
        Purpose = purpose,
        CodeHash = codeHash,
        CreatedAt = now,
        ExpiresAt = now + ttl,
    };

    public bool IsUsable(DateTimeOffset now, int maxAttempts) => ConsumedAt is null && now < ExpiresAt && Attempts < maxAttempts;
}

/// <summary>Fills <c>{name}</c> placeholders; unknown names are left as they are.</summary>
internal static class TemplateText
{
    public static string Render(string text, IReadOnlyDictionary<string, string> data, bool arabic)
    {
        System.Text.StringBuilder result = new(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            int open = text.IndexOf('{', i);
            int close = open < 0 ? -1 : text.IndexOf('}', open + 1);
            if (open < 0 || close < 0)
            {
                result.Append(text, i, text.Length - i);
                break;
            }

            result.Append(text, i, open - i);
            string name = text[(open + 1)..close];
            string? value = data.GetValueOrDefault(name + (arabic ? "Ar" : "En")) ?? data.GetValueOrDefault(name);
            result.Append(value ?? text[open..(close + 1)]);
            i = close + 1;
        }

        return result.ToString();
    }
}
