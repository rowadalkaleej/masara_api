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

/// <summary>An in-app notification of one user, kept in both languages. Its names are marked, see <see cref="TemplateText.RenderInApp"/>.</summary>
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
        TitleAr = TemplateText.Cut(titleAr, TitleMaxLength),
        TitleEn = TemplateText.Cut(titleEn, TitleMaxLength),
        BodyAr = TemplateText.Cut(bodyAr, BodyMaxLength),
        BodyEn = TemplateText.Cut(bodyEn, BodyMaxLength),
        Link = link,
        StudentId = studentId,
        SubjectId = subjectId,
        IsForGuardian = isForGuardian,
        CreatedAt = now,
    };

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;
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

    public void Update(string titleAr, string titleEn, string bodyAr, string bodyEn)
    {
        TitleAr = titleAr.Trim();
        TitleEn = titleEn.Trim();
        BodyAr = bodyAr.Trim();
        BodyEn = bodyEn.Trim();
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

/// <summary>
/// What each placeholder of a template stands for. This is the one place that tells a name from the rest: a new placeholder goes into one of the two
/// lists, which a test of every seeded template asks for.
/// </summary>
internal static class TemplatePlaceholders
{
    /// <summary>A name that somebody gave, of a person or a thing. It can be in the other language than the text around it, so it is marked in the app.</summary>
    public static readonly IReadOnlySet<string> Names =
        new HashSet<string>(StringComparer.Ordinal) { "student", "teacher", "user", "by", "branch", "grade", "group", "name", "title" };

    /// <summary>A date, a number, a code, a link, and words that come in the language of the text or as somebody wrote them.</summary>
    public static readonly IReadOnlySet<string> Plain =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "number", "count", "code", "minutes", "link", "date", "from", "to", "due", "until", "requested", "backupDay", "what", "outcome", "reason",
        };
}

/// <summary>Fills <c>{name}</c> placeholders; unknown names are left as they are.</summary>
internal static class TemplateText
{
    private const char NameOpens = '\u2068';
    private const char Closes = '\u2069';

    /// <summary>The text for the channels outside the app, where nothing reads a mark.</summary>
    public static string Render(string text, IReadOnlyDictionary<string, string> data, bool arabic) => Fill(text, data, arabic, (_, value) => value);

    /// <summary>The text for the app, with each name between U+2068 and U+2069. By these the web app gives a name its own language, for a screen reader.</summary>
    public static string RenderInApp(string text, IReadOnlyDictionary<string, string> data, bool arabic) =>
        Fill(text, data, arabic, (placeholder, value) => TemplatePlaceholders.Names.Contains(placeholder) ? Marked(value) : value);

    /// <summary>At most <paramref name="max"/> characters, marks included, where each one that is open is closed too.</summary>
    public static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        int end = max;
        int open = OpenIn(text.AsSpan(0, end));
        while (end > 0 && (end + open > max || IsOpening(text[end - 1]) || char.IsHighSurrogate(text[end - 1])))
        {
            open = OpenIn(text.AsSpan(0, --end));
        }

        return text[..end] + new string(Closes, open);
    }

    /// <summary>How many marks still wait for their closing one.</summary>
    private static int OpenIn(ReadOnlySpan<char> text)
    {
        int open = 0;
        foreach (char c in text)
        {
            open = IsOpening(c) ? open + 1 : c == Closes && open > 0 ? open - 1 : open;
        }

        return open;
    }

    private static bool IsOpening(char c) => c is '\u2066' or '\u2067' or NameOpens;

    /// <summary>A mark inside the name itself would end it too early.</summary>
    private static string Marked(string name)
    {
        string plain = string.Concat(name.Where(c => !IsOpening(c) && c != Closes));
        return plain.Length == 0 ? plain : NameOpens + plain + Closes;
    }

    private static string Fill(string text, IReadOnlyDictionary<string, string> data, bool arabic, Func<string, string, string> write)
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
            result.Append(value is null ? text[open..(close + 1)] : write(name, value));
            i = close + 1;
        }

        return result.ToString();
    }
}
