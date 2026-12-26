using SharedKernel;

namespace Conversations.Domain;

internal static class ConversationsErrors
{
    /// <summary>Also the answer to a user who takes no part in the conversation, so nobody learns that it exists.</summary>
    public static readonly Error ConversationNotFound = Error.NotFound("conversations.conversations.not_found", "The conversation was not found.");

    public static readonly Error ReadOnly = Error.Forbidden("conversations.conversations.read_only", "You may read this conversation but not write in it.");

    public static readonly Error ClosingNotAllowed = Error.Forbidden("conversations.conversations.closing_not_allowed", "Only a Supervisor may close this conversation.");

    public static readonly Error MessageNotFound = Error.NotFound("conversations.messages.not_found", "The message was not found.");

    public static readonly Error NotAuthor = Error.Forbidden("conversations.messages.not_author", "Only the person who wrote a message may edit or delete it.");

    public static readonly Error MessageGone = Error.Conflict("conversations.messages.gone", "The message was deleted or hidden.");

    public static readonly Error HidingNotAllowed = Error.Forbidden("conversations.messages.hiding_not_allowed", "You may not hide messages in this conversation.");

    public static readonly Error CannotBeHidden = Error.Forbidden("conversations.messages.cannot_be_hidden", "This message may not be hidden.");

    public static readonly Error TextRequired =
        new ValidationError([new FieldError("text", "validation.required", "A message without files needs text.")]);

    /// <summary>Also the answer for a file of a deleted or hidden message.</summary>
    public static readonly Error AttachmentNotFound = Error.NotFound("conversations.attachments.not_found", "The file was not found.");

    public static readonly Error AttachmentType = Error.BadRequest("conversations.attachments.type", "A file must be an image, a PDF, an audio file or a video.");

    public static readonly Error AttachmentTooLarge = Error.BadRequest("conversations.attachments.too_large", "The file is larger than a file of its kind may be.");

    public static readonly Error AuditNotAllowed = Error.Forbidden("conversations.audit.not_allowed", "You may not read the audit of this conversation.");

    public static readonly Error MembersNotAllowed = Error.Forbidden("conversations.members.not_allowed",
        "Only a Supervisor may add or remove a care team member.");

    /// <summary>Also for a member of the care team who no longer works in the student's branch.</summary>
    public static readonly Error MemberNotOnCareTeam = Error.Conflict("conversations.members.not_on_care_team",
        "This person is not on the student's care team.");

    public static readonly Error MemberAlreadyAdded = Error.Conflict("conversations.members.already_added",
        "This person was already added to the conversation.");

    public static readonly Error MemberNotFound = Error.NotFound("conversations.members.not_found", "This person is not in the conversation.");

    public static readonly Error HistoryNotAllowed = Error.Forbidden("conversations.history.not_allowed",
        "Only the Head Supervisor may hide a conversation or move it to another student.");

    /// <summary>The answer to every change of a hidden conversation, for the one who still reads it; for everyone else it is
    /// <see cref="ConversationNotFound"/>.</summary>
    public static readonly Error AlreadyHidden = Error.Conflict("conversations.history.already_hidden", "The conversation is hidden and changes no more.");

    public static readonly Error MoveStudentNotAllowed = Error.Conflict("conversations.history.student_not_allowed",
        "The conversation can only be moved to another student whom the guardian who opened it has access to.");

    public static readonly Error ResponseTimeNotAllowed = Error.Forbidden("conversations.response_time.not_allowed",
        "Only a Supervisor may read or set the response time.");

    /// <summary>Also the answer for a student who is not the caller's child.</summary>
    public static readonly Error StudentNotFound = Error.NotFound("conversations.questions.student_not_found", "The student was not found.");

    /// <summary>For a new question, a message in an existing conversation, and an edit or a delete. Only for a guardian
    /// with access to the student; everyone else gets <see cref="StudentNotFound"/> or <see cref="ConversationNotFound"/>.</summary>
    public static readonly Error BranchInactive = Error.Conflict("conversations.questions.branch_inactive",
        "The student's branch is deactivated. The student has to be moved to another branch first.");
}
