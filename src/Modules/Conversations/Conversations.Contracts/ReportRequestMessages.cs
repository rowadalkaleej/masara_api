using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Students.Contracts;

namespace Conversations.Contracts;

/// <summary>The progress report that a line of a report request leads to.</summary>
/// <param name="ReportId">Of its newest version.</param>
/// <param name="FirstDay">The period of the report, with <paramref name="LastDay"/>.</param>
/// <param name="IsWithdrawn">The guardians do not read the report any more. The conversation goes on.</param>
public sealed record ConversationLineReport(Guid ReportId, DateOnly FirstDay, DateOnly LastDay, bool IsWithdrawn);

/// <summary>A guardian with access asks for a progress report about their child, as often as they like. Without a note the conversation starts with no
/// message.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record OpenReportRequestCommand(Guid StudentId, string Note) : ICommand<ConversationDetails>;

/// <summary>A Supervisor of the branch or the Head Supervisor answers a report request with a published report of the student, once with each. It counts as
/// their message. 403 for the others who take part, 404 for anyone else.</summary>
public sealed record LinkReportCommand(Guid ConversationId, Guid ReportId) : ICommand<ConversationLine>;

/// <summary>Takes a linked report out of the request again, for the same people. Nobody is notified, and the status stays. The report can be linked
/// again.</summary>
/// <param name="ReportId">Any version of the report.</param>
public sealed record RemoveReportLinkCommand(Guid ConversationId, Guid ReportId) : ICommand;
