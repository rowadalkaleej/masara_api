using BuildingBlocks.Messaging;

namespace Conversations.Contracts;

/// <summary>What a report discussion has beside what every conversation has: the published progress report that it is about.</summary>
/// <param name="ReportId">Of its newest version.</param>
/// <param name="FirstDay">The period of the report, with <paramref name="LastDay"/>.</param>
/// <param name="IsWithdrawn">The guardians do not read the report any more, and nobody writes in the discussion.</param>
public sealed record ReportDiscussionDetails(Guid ReportId, DateOnly FirstDay, DateOnly LastDay, bool IsWithdrawn);

/// <summary>A guardian with access, a Supervisor of the student's branch or the Head Supervisor writes about a published progress report. A report has one
/// discussion: when there is one already, the message goes into it. 403 for the others who read the report, 404 for who does not, 409 before it is
/// published and after it was withdrawn.</summary>
public sealed record OpenReportDiscussionCommand(Guid ReportId, string Message) : ICommand<OpenedReportDiscussion>;

/// <param name="IsNew">False when the discussion was there already.</param>
public sealed record OpenedReportDiscussion(ConversationDetails Conversation, bool IsNew);
