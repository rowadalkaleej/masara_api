using BuildingBlocks.Messaging;

namespace Conversations.Contracts;

/// <summary>What a report discussion has beside what every conversation has: the published progress report that it is about.</summary>
/// <param name="FirstDay">The period of the report, with <paramref name="LastDay"/>.</param>
public sealed record ReportDiscussionDetails(Guid ReportId, DateOnly FirstDay, DateOnly LastDay);

/// <summary>A guardian with access, a Supervisor of the student's branch or the Head Supervisor writes about a published progress report. A report has one
/// discussion: when there is one already, the message goes into it. 403 for the others who read the report, 404 for who does not, 409 before it is
/// published.</summary>
public sealed record OpenReportDiscussionCommand(Guid ReportId, string Message) : ICommand<OpenedReportDiscussion>;

/// <param name="IsNew">False when the discussion was there already.</param>
public sealed record OpenedReportDiscussion(ConversationDetails Conversation, bool IsNew);
