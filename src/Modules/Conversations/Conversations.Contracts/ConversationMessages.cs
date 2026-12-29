using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Students.Contracts;

namespace Conversations.Contracts;

public sealed record ConversationStudent(Guid Id, string FullNameAr, string? FullNameEn);

public sealed record ConversationPerson(Guid UserId, string FullName, string? FullNameEn);

/// <summary>A file on a message. <see cref="Kind"/> is <c>Image</c>, <c>Pdf</c>, <c>Audio</c> or <c>Video</c>.</summary>
public sealed record ConversationAttachment(Guid Id, string FileName, string ContentType, string Kind, long Size);

/// <summary>A guardian who read a message, and when they first did. <see cref="Name"/> is null when their account was erased since.</summary>
public sealed record ConversationReader(Guid UserId, string? Name, string? NameEn, DateTimeOffset ReadAt);

/// <summary>Whether a guardian with access is online now, and when they last were: <see cref="LastSeenAt"/> is null while
/// they are online, and for someone who never was. Online is having a live connection open, or having had one less than half
/// a minute ago. The client sends no sign of life of its own: a device that drops off the network without closing its
/// connection counts as online until sending to it fails, which may take minutes.</summary>
public sealed record ConversationPresence(Guid UserId, string Name, string? NameEn, bool IsOnline, DateTimeOffset? LastSeenAt);

/// <summary>
/// <see cref="Author"/> is null for a guardian whose account was erased since. <see cref="AuthorRole"/> is what the author wrote it as: <c>Guardian</c>, <c>Supervisor</c> (also for the Head
/// Supervisor) or <c>CareTeamMember</c>. <see cref="State"/> is <c>Normal</c>, <c>Edited</c>, <c>Deleted</c> or <c>Hidden</c>. A deleted or
/// hidden message is a line in the conversation: no text (null) and no files. The text of a message that is only files
/// is empty. <see cref="ReadBy"/> is there for the Supervisors, on the messages their side wrote: the guardians who read
/// it, the first one first, or none. It is absent from every other message, and from everything a guardian gets.
/// </summary>
public sealed record ConversationMessageItem(
    Guid Id,
    ConversationPerson? Author,
    string AuthorRole,
    string? Text,
    DateTimeOffset SentAt,
    string State,
    DateTimeOffset? EditedAt,
    IReadOnlyList<ConversationAttachment> Attachments,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ConversationReader>? ReadBy);

/// <summary>One edit, delete or hide of a message, or what was done to the whole conversation. <see cref="Action"/> is
/// <c>Edited</c>, <c>Deleted</c> or <c>Hidden</c>; <see cref="OldText"/> is the text before it, <see cref="NewText"/> the text
/// after an edit. <see cref="FileNames"/> are the names of the files it had. For the whole conversation it is
/// <c>ConversationHidden</c> or <c>ConversationMoved</c>: there is a <see cref="Reason"/>, no message, and the old text is
/// empty. <see cref="FromStudent"/> and <see cref="ToStudent"/> are there for a move. For <c>ReportRemoved</c> there is a <see cref="Report"/>, and no message and no reason. <see cref="By"/> is null for a guardian whose account was erased
/// since.</summary>
public sealed record ConversationAuditItem(
    Guid Id,
    Guid? MessageId,
    string Action,
    ConversationPerson? By,
    DateTimeOffset At,
    string OldText,
    string? NewText,
    IReadOnlyList<string> FileNames,
    string? Reason,
    ConversationStudent? FromStudent,
    ConversationStudent? ToStudent,
    ConversationAuditReport? Report);

/// <summary>The progress report that was taken out of a conversation, as it was then, with its period.</summary>
public sealed record ConversationAuditReport(Guid ReportId, DateOnly FirstDay, DateOnly LastDay);

/// <summary>A file sent with a message. The name is the sender's; what the file is follows from its content.</summary>
public sealed record AttachmentUpload(string FileName, long Size, Stream Content);

/// <summary>A file opened for reading. The caller disposes <see cref="Content"/>.</summary>
public sealed record AttachmentContent(Stream Content, string ContentType, string FileName);

/// <summary>A conversation with all its messages, oldest first. <see cref="BranchId"/> is the student's branch now: the
/// branch inbox it is in. <see cref="CanWrite"/>, <see cref="CanHideMessages"/> and <see cref="CanReadAudit"/> are about
/// the caller, as the participant they take part as; the Head Supervisor also reads the audit as a guardian, and an Organization
/// Administrator as an added member. One who can write may still be refused, while the student's branch is deactivated. <see cref="Status"/> is <c>WaitingForSupervisor</c>, <c>WaitingForGuardian</c> or <c>Closed</c>.
/// <see cref="CanClose"/> and <see cref="Presence"/> are there for the Supervisors: whether there is something to close, and
/// every guardian with access. They are absent from what a guardian gets. <see cref="Members"/> are the care team members who
/// were added and not removed, for those with <see cref="CanManageMembers"/>, and null for the others. <see cref="Lines"/> are there for
/// everyone, the oldest first. <see cref="CanActOnHistory"/> is there for the Head Supervisor, who may hide the conversation or move it. Only
/// they still read it when <see cref="IsHidden"/>, and nobody does anything in it then: every flag but
/// <see cref="CanReadAudit"/> is false. <see cref="ActivityRequest"/> is there for that kind only, and such a conversation may have no
/// message. <see cref="ReportDiscussion"/> is there for that kind only. <see cref="OpenedBy"/> is null for a guardian whose account was erased
/// since. <see cref="IsStudentSuspended"/> is there, and true, while a suspension of the student stands: then the staff only read it, every flag
/// but <see cref="CanReadAudit"/> is false, and no guardian gets it.</summary>
public sealed record ConversationDetails(
    Guid Id,
    string Kind,
    ConversationStudent Student,
    Guid BranchId,
    string Title,
    string Status,
    ConversationPerson? OpenedBy,
    DateTimeOffset OpenedAt,
    bool CanWrite,
    bool CanHideMessages,
    bool CanReadAudit,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CanClose,
    IReadOnlyList<ConversationMessageItem> Messages,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ConversationPresence>? Presence,
    bool CanManageMembers,
    IReadOnlyList<ConversationMember>? Members,
    IReadOnlyList<ConversationLine> Lines,
    bool CanActOnHistory,
    bool IsHidden,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ActivityRequestDetails? ActivityRequest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReportDiscussionDetails? ReportDiscussion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsStudentSuspended);

/// <summary>A care team member who was added to a conversation. <see cref="Permission"/> is <c>Read</c> or
/// <c>ReadAndWrite</c>. Without <see cref="HasAccess"/> they no longer work in the student's branch: they reach the conversation
/// no more, and do again once they are back, unless they are removed. Someone who left the care team is removed.</summary>
public sealed record ConversationMember(ConversationPerson User, string Permission, ConversationPerson AddedBy, DateTimeOffset AddedAt, bool HasAccess);

/// <summary>A line in the conversation that is not a message. <see cref="Kind"/> is <c>MemberAdded</c> or
/// <c>MemberRemoved</c>: a care team member, <see cref="Person"/>, was added or removed by a Supervisor. Or it is <c>ActivityDone</c> or
/// <c>ActivityUndone</c>: a guardian marked <see cref="Activity"/> done or took the mark off, and there is no person. Or it is <c>ReportLinked</c>: a Supervisor answered a report
/// request with <see cref="Report"/>, and there is no person. <see cref="By"/> is null for
/// a guardian whose account was erased since. The id is a text, not that of anything else.</summary>
public sealed record ConversationLine(
    string Id,
    string Kind,
    ConversationPerson? Person,
    ConversationPerson? By,
    DateTimeOffset At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConversationLineActivity? Activity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConversationLineReport? Report = null);

/// <summary>A conversation in a list. <see cref="IsOverdue"/> is there for the Supervisors and the Organization
/// Administrator, in the branch inbox: whether it has waited for a Supervisor longer than the response time, at any hour. It
/// is a mark and not a status, and absent from what a guardian gets. <see cref="IsHidden"/> is there for the Head Supervisor,
/// in the branch inbox: nobody else is given a hidden one.</summary>
public sealed record ConversationItem(
    Guid Id,
    string Kind,
    ConversationStudent Student,
    string Title,
    string Status,
    DateTimeOffset OpenedAt,
    DateTimeOffset LastMessageAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsOverdue,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsHidden);

/// <summary>The conversations about the signed-in guardian's own children, the one written in last first.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record ListMyConversationsQuery(int Page = 1, int PageSize = 20) : IQuery<PageResponse<ConversationItem>>;

/// <summary>A conversation with a message of the school, or a report that answers a request, that the guardian has not read, and the child it is about.</summary>
/// <param name="HasNewMessage">False when only a report is new.</param>
public sealed record UnopenedConversation(Guid ConversationId, Guid StudentId, bool HasNewMessage);

/// <summary>The conversations about the signed-in guardian's own children that hold something new to them, the one written in last
/// first. None about a child who left the school: what a guardian reads then is not recorded.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record ListUnopenedConversationsQuery : IQuery<IReadOnlyList<UnopenedConversation>>;

/// <summary>
/// The branch inbox: the conversations about the students who are in the branch now, the one written in last first. For
/// the Supervisors of the branch and the Head Supervisor, and for those who only read: the Organization Administrators and
/// the branch's Branch Managers and Academic Coordinators. The permission is the one they see the branch's students with,
/// and holding it without being one of them is not enough (404).
/// </summary>
[RequiresPermission(StudentsPermissions.StudentsView)]
public sealed record GetBranchInboxQuery(Guid BranchId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<ConversationItem>>, IBranchScoped;

/// <summary>Writes a message (text, files or both) as the participant the caller is. The status follows from who wrote;
/// nobody sets it.</summary>
public sealed record WriteMessageCommand(Guid ConversationId, string Text, IReadOnlyList<AttachmentUpload> Files) : ICommand<ConversationMessageItem>;

/// <summary>Changes the text of the caller's own message, at any time. Its files stay as they are. The same text changes
/// nothing.</summary>
public sealed record EditMessageCommand(Guid ConversationId, Guid MessageId, string Text) : ICommand<ConversationMessageItem>;

/// <summary>Deletes the caller's own message, at any time: readers get a line in its place. Nothing is erased.</summary>
public sealed record DeleteMessageCommand(Guid ConversationId, Guid MessageId) : ICommand;

/// <summary>A Supervisor of the branch or the Head Supervisor hides a guardian's message: readers get a line in its
/// place. Nothing is erased.</summary>
public sealed record HideMessageCommand(Guid ConversationId, Guid MessageId) : ICommand;

/// <summary>Opens a file of a message, for the people who take part in the conversation; 404 for anyone else.</summary>
public sealed record GetAttachmentQuery(Guid ConversationId, Guid AttachmentId) : IQuery<AttachmentContent>;

/// <summary>What was edited, deleted and hidden in the conversation, which reports were taken out of it, and what was done to the whole of it, oldest first. For the
/// Supervisors of the branch, the Head Supervisor and the Organization Administrators; 403 for the
/// others who take part, 404 for anyone who takes no part.</summary>
public sealed record GetConversationAuditQuery(Guid ConversationId) : IQuery<IReadOnlyList<ConversationAuditItem>>;

/// <summary>For the people who take part in it; 404 for anyone else.</summary>
public sealed record GetConversationQuery(Guid Id) : IQuery<ConversationDetails>;

/// <summary>A guardian with access opens a Question about their child, with its first message.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record OpenQuestionCommand(Guid StudentId, string Title, string Message, IReadOnlyList<AttachmentUpload> Files) : ICommand<ConversationDetails>;

/// <summary>The student, when the caller can start a conversation with the guardians now: a Supervisor of the student's branch or the Head Supervisor. Else why
/// not, as <see cref="StartConversationCommand"/> says it: 403 for the others who know the student, 404 for anyone else, and 409 for a student who left or is
/// suspended, a closed Guardian portal, and a student without a guardian who can sign in.</summary>
public sealed record GetStudentToWriteAboutQuery(Guid StudentId) : IQuery<ConversationStudent>;

/// <summary>A Supervisor opens a Question to the guardians of a student, with its first message.</summary>
public sealed record StartConversationCommand(Guid StudentId, string Title, string Message, IReadOnlyList<AttachmentUpload> Files) : ICommand<ConversationDetails>;
