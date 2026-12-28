using System.Globalization;
using Conversations.Domain.Core;

namespace Conversations.Domain.BranchInbox;

/// <summary>What the kind Report request (glossary) adds to a conversation.</summary>
internal static class ReportRequest
{
    /// <summary>The title of the conversation, which has one text for everyone who reads it: with the day of the request, in both languages.</summary>
    public static string TitleOf(DateOnly day) => string.Create(CultureInfo.InvariantCulture, $"طلب تقرير · Report request · {day:yyyy-MM-dd}");

    /// <summary>Whether someone who takes part as <paramref name="caller"/> links reports to a request and removes them: the Supervisors do.</summary>
    public static bool MayBeAnsweredBy(Participant caller) => caller.Source == ParticipantSources.Supervisors;
}

/// <summary>A progress report that answers a report request, which is known by the id of its first version only. Removing it keeps the row, which is then shown
/// to nobody.</summary>
internal sealed class ReportRequestLink
{
    private ReportRequestLink()
    {
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public Guid ReportId { get; private set; }
    public Guid LinkedBy { get; private set; }
    public DateTimeOffset LinkedAt { get; private set; }
    public Guid? RemovedBy { get; private set; }
    public DateTimeOffset? RemovedAt { get; private set; }

    public static ReportRequestLink Of(Conversation request, Guid reportId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = request.Id,
        ReportId = reportId,
        LinkedBy = by,
        LinkedAt = now,
    };

    public void Remove(Guid by, DateTimeOffset now) => (RemovedBy, RemovedAt) = (by, now);
}

/// <summary>When a guardian last read a report request: what was linked by then is not new to them. Beside their <see cref="ReadMark"/>, which names a message, and
/// a report is none.</summary>
internal sealed class ReportRequestRead
{
    private ReportRequestRead()
    {
    }

    public Guid ConversationId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset ReadAt { get; private set; }

    public static ReportRequestRead Create(Guid conversationId, Guid userId, DateTimeOffset now) => new() { ConversationId = conversationId, UserId = userId, ReadAt = now };

    public void ReadAgain(DateTimeOffset now) => ReadAt = now;
}
