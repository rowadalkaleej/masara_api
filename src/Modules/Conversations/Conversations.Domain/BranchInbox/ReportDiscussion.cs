using System.Globalization;
using Conversations.Domain.Core;

namespace Conversations.Domain.BranchInbox;

/// <summary>What the kind Report discussion has beside its conversation: the progress report, which is known by the id of its first version only. A report has one, for all its
/// versions.</summary>
internal sealed class ReportDiscussion
{
    private ReportDiscussion()
    {
    }

    public Guid ConversationId { get; private set; }
    public Guid ReportId { get; private set; }

    public static ReportDiscussion For(Conversation conversation, Guid reportId) => new() { ConversationId = conversation.Id, ReportId = reportId };

    /// <summary>The title of the conversation, which has one text for everyone who reads it: by the period of the report, in both languages.</summary>
    public static string TitleOf(DateOnly firstDay, DateOnly lastDay) =>
        string.Create(CultureInfo.InvariantCulture, $"تقرير التقدّم · Progress report · {firstDay:yyyy-MM-dd} – {lastDay:yyyy-MM-dd}");
}
