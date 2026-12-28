using System.Globalization;

namespace Conversations.Domain.BranchInbox;

/// <summary>What the kind Report request (glossary) adds to a conversation.</summary>
internal static class ReportRequest
{
    /// <summary>The title of the conversation, which has one text for everyone who reads it: with the day of the request, in both languages.</summary>
    public static string TitleOf(DateOnly day) => string.Create(CultureInfo.InvariantCulture, $"طلب تقرير · Report request · {day:yyyy-MM-dd}");
}
