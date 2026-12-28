using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Students.Contracts;

namespace Conversations.Contracts;

/// <summary>A guardian with access asks for a progress report about their child, as often as they like. Without a note the conversation starts with no
/// message.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record OpenReportRequestCommand(Guid StudentId, string Note) : ICommand<ConversationDetails>;
