using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Students.Contracts;

namespace Conversations.Contracts;

/// <summary>A text in Arabic, in English or in both.</summary>
public sealed record ConversationText(string? Ar, string? En);

/// <summary>What a Supervisor can ask the guardians of a student to do at home, by the student's Active IEP. <see cref="Today"/> is the date
/// in the student's branch, the first that an activity can have.</summary>
public sealed record ActivityOffer(Guid IepId, ConversationStudent Student, DateOnly Today, IReadOnlyList<OfferedActivity> Activities);

/// <param name="SourceId">What an activity of a new request is named by.</param>
/// <param name="IsSuggested">The family activity suggested for the objective. Otherwise it is in the family role of the IEP.</param>
public sealed record OfferedActivity(Guid SourceId, bool IsSuggested, Guid ObjectiveId, ConversationText Objective, ConversationText Instruction);

/// <summary>For a Supervisor of the student's branch and the Head Supervisor; 403 for the others who know the student, 404 for anyone else. 409
/// when there is nothing to send.</summary>
public sealed record GetActivityOfferQuery(Guid StudentId) : IQuery<ActivityOffer>;

/// <param name="SourceId">The <see cref="OfferedActivity.SourceId"/>. The API reads the objective from the IEP.</param>
/// <param name="Instruction">As the Supervisor wants it said; null for the one that is offered.</param>
/// <param name="DueOn">Not before today in the student's branch.</param>
public sealed record NewActivity(Guid? SourceId, ConversationText? Instruction, DateOnly? DueOn);

/// <summary>A Supervisor asks the guardians of a student to do activities at home. The message is optional. For those of
/// <see cref="GetActivityOfferQuery"/>.</summary>
public sealed record OpenActivityRequestCommand(Guid StudentId, string Title, IReadOnlyList<NewActivity> Activities, string Message) : ICommand<ConversationDetails>;

/// <summary>What an activity request has beside what every conversation has.</summary>
/// <param name="CanMark">The caller marks activities done and takes marks off: a guardian who may write, while the IEP is Active.</param>
/// <param name="IsIepEnded">The IEP is not Active any more: no mark is set or taken off.</param>
public sealed record ActivityRequestDetails(IReadOnlyList<ActivityItem> Activities, bool CanMark, bool IsIepEnded);

/// <param name="Objective">In the words it was sent with, like <paramref name="Instruction"/>.</param>
/// <param name="Done">Null while it is not done.</param>
public sealed record ActivityItem(
    Guid Id, Guid ObjectiveId, ConversationText Objective, ConversationText Instruction, DateOnly? DueOn, ActivityDoneMark? Done);

/// <param name="By">Null for a guardian whose account was erased since.</param>
/// <param name="Photo">Opened like the file of a message.</param>
public sealed record ActivityDoneMark(Guid Id, ConversationPerson? By, DateTimeOffset At, string? Note, ConversationAttachment? Photo);

/// <summary>What a line about a done mark says beside who and when. <see cref="Note"/> and <see cref="Photo"/> are there while the mark
/// stands.</summary>
public sealed record ConversationLineActivity(Guid ActivityId, ConversationText Objective, string? Note, ConversationAttachment? Photo);

/// <summary>A guardian with access marks an activity done, with an optional note and at most one photo. Nobody is told, and the status stays.
/// 403 for the others who take part, 409 when it is done already or the IEP has ended.</summary>
public sealed record MarkActivityDoneCommand(Guid ConversationId, Guid ActivityId, string? Note, IReadOnlyList<AttachmentUpload> Photos) : ICommand<ActivityItem>;

/// <summary>A guardian with access takes a mark off, whoever set it. The rules are those of <see cref="MarkActivityDoneCommand"/>.</summary>
public sealed record RemoveDoneMarkCommand(Guid ConversationId, Guid DoneMarkId) : ICommand;

/// <summary>An open activity request with activities that are not done yet.</summary>
public sealed record ActivitiesToDo(Guid ConversationId, Guid StudentId, string Title, int Count);

/// <summary>Those about the signed-in guardian's own children, the first asked first. Not one whose IEP has ended.</summary>
[RequiresPermission(StudentsPermissions.MyChildrenView)]
public sealed record ListActivitiesToDoQuery : IQuery<IReadOnlyList<ActivitiesToDo>>;
