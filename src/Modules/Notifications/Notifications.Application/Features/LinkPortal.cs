using Identity.Contracts.Access;

namespace Notifications.Application.Features;

/// <summary>Which portal of the reader a notification's link belongs to. The pages of a guardian's children are the
/// guardian's; a conversation is the guardian's when it is about one of the reader's children, as the Conversations module
/// treats a Supervisor there; every other page is the staff's.</summary>
internal static class LinkPortal
{
    public static Portal? Of(string? link, Guid? studentId, IReadOnlySet<Guid> children) => Segments(link) switch
    {
        null => null,
        ["my-children", ..] => Portal.Guardian,
        _ when IsConversation(link) && studentId is { } student && children.Contains(student) => Portal.Guardian,
        _ => Portal.Staff,
    };

    /// <summary>Only these links need the reader's children.</summary>
    public static bool IsConversation(string? link) => Segments(link) is ["conversations", var id] && Guid.TryParse(id, out _);

    private static string[]? Segments(string? link) =>
        string.IsNullOrEmpty(link) ? null : link.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
}
