using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Students.Contracts;

namespace Conversations.Contracts;

public sealed record ConversationStudent(Guid Id, string FullNameAr, string? FullNameEn);

public sealed record ConversationPerson(Guid UserId, string FullName, string? FullNameEn);

/// <summary><see cref="AuthorRole"/> is what the author wrote it as: <c>Guardian</c> or <c>Supervisor</c> (also for the
/// Head Supervisor).</summary>
public sealed record ConversationMessageItem(Guid Id, ConversationPerson Author, string AuthorRole, string Text, DateTimeOffset SentAt);

/// <summary>A conversation with all its messages, oldest first. <see cref="BranchId"/> is the student's branch now: the
/// branch inbox it is in.</summary>
public sealed record ConversationDetails(
    Guid Id,
    string Kind,
    ConversationStudent Student,
    Guid BranchId,
    string Title,
    string Status,
    ConversationPerson OpenedBy,
    DateTimeOffset OpenedAt,
    IReadOnlyList<ConversationMessageItem> Messages);

/// <summary>A conversation in a list.</summary>
public sealed record ConversationItem(
    Guid Id,
    string Kind,
    ConversationStudent Student,
    string Title,
    string Status,
    DateTimeOffset OpenedAt,
    DateTimeOffset LastMessageAt);

/// <summary>The conversations about the signed-in guardian's own children, the one written in last first.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record ListMyConversationsQuery(int Page = 1, int PageSize = 20) : IQuery<PageResponse<ConversationItem>>;

/// <summary>
/// The branch inbox: the conversations about the students who are in the branch now, the one written in last first. For
/// the Supervisors of the branch and the Head Supervisor; the permission is the one they see the branch's students with,
/// and holding it without being one of them is not enough (404).
/// </summary>
[RequiresPermission(StudentsPermissions.StudentsView)]
public sealed record GetBranchInboxQuery(Guid BranchId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<ConversationItem>>, IBranchScoped;

/// <summary>Writes a message as the participant the caller is. The status follows from who wrote; nobody sets it.</summary>
public sealed record WriteMessageCommand(Guid ConversationId, string Text) : ICommand<ConversationMessageItem>;

/// <summary>For the people who take part in it; 404 for anyone else.</summary>
public sealed record GetConversationQuery(Guid Id) : IQuery<ConversationDetails>;

/// <summary>A guardian with access opens a Question about their child, with its first message.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record OpenQuestionCommand(Guid StudentId, string Title, string Message) : ICommand<ConversationDetails>;
