using SharedKernel;

namespace Conversations.Domain;

internal static class ConversationsErrors
{
    /// <summary>Also the answer to a user who takes no part in the conversation, so nobody learns that it exists.</summary>
    public static readonly Error ConversationNotFound = Error.NotFound("conversations.conversations.not_found", "The conversation was not found.");

    public static readonly Error ReadOnly = Error.Forbidden("conversations.conversations.read_only", "You may read this conversation but not write in it.");

    /// <summary>For opening one about the student, and for every change of one: a message, an edit, a delete, hiding, closing, the members, and moving it from or to the
    /// student. The guardians do not get it: for them it is <see cref="ConversationNotFound"/>.</summary>
    public static readonly Error StudentSuspended = Error.Conflict("conversations.conversations.student_suspended",
        "The student is suspended: their conversations are only read until that is lifted.");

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

    /// <summary>Where only a photo is taken.</summary>
    public static readonly Error ImageRequired = Error.BadRequest("conversations.attachments.image_required", "The file must be an image.");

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

    /// <summary>Also the answer for a student of a branch the caller does not supervise.</summary>
    public static readonly Error ActivityStudentNotFound = Error.NotFound("conversations.activity_requests.student_not_found", "The student was not found.");

    public static readonly Error ActivityRequestNotAllowed = Error.Forbidden("conversations.activity_requests.opening_not_allowed",
        "Only a Supervisor may open an activity request.");

    public static readonly Error ActivityStudentLeft = Error.Conflict("conversations.activity_requests.student_left", "The student has left the school.");

    public static readonly Error NoActiveIep = Error.Conflict("conversations.activity_requests.no_active_iep", "The student has no Active IEP.");

    public static readonly Error NothingToSend = Error.Conflict("conversations.activity_requests.nothing_to_send",
        "The family role of the IEP has no activity to send.");

    public static readonly Error ActivityNotOffered = Error.Conflict("conversations.activity_requests.not_offered",
        "An activity is no longer among those that the IEP offers.");

    public static readonly Error MarkingNotAllowed = Error.Forbidden("conversations.activity_requests.marking_not_allowed",
        "Only a guardian may mark an activity done.");

    /// <summary>For marking and for taking a mark off.</summary>
    public static readonly Error IepEnded = Error.Conflict("conversations.activity_requests.iep_ended",
        "The IEP of these activities has ended, so their marks change no more.");

    public static readonly Error ActivityNotFound = Error.NotFound("conversations.activity_requests.activity_not_found", "The activity was not found.");

    public static readonly Error AlreadyDone = Error.Conflict("conversations.activity_requests.already_done", "The activity is marked done already.");

    public static readonly Error DoneMarkNotFound = Error.NotFound("conversations.activity_requests.mark_not_found", "The done mark was not found.");

    public static readonly Error DoneMarkRemoved = Error.Conflict("conversations.activity_requests.mark_removed", "The done mark was taken off already.");

    /// <summary>Also the answer to who may not see the report, and to a guardian before it is published.</summary>
    public static readonly Error ReportNotFound = Error.NotFound("conversations.report_discussions.report_not_found", "The progress report was not found.");

    public static readonly Error ReportDiscussionNotAllowed = Error.Forbidden("conversations.report_discussions.opening_not_allowed",
        "Only a guardian or a Supervisor may open the discussion of a report.");

    public static readonly Error ReportNotPublished = Error.Conflict("conversations.report_discussions.not_published",
        "Only a published progress report has a discussion.");

    /// <summary>For opening its discussion, and for each message, edit and delete in it.</summary>
    public static readonly Error ReportWithdrawn = Error.Conflict("conversations.report_discussions.report_withdrawn",
        "The progress report was withdrawn, so nobody writes about it any more.");

    public static readonly Error ReportStudentLeft = Error.Conflict("conversations.report_discussions.student_left", "The student has left the school.");

    public static readonly Error AnsweringRequestNotAllowed = Error.Forbidden("conversations.report_requests.answering_not_allowed",
        "Only a Supervisor may answer a report request with a report.");

    public static readonly Error NotAReportRequest = Error.Conflict("conversations.report_requests.not_a_request", "This conversation is not a report request.");

    /// <summary>Also the answer for a report of another student.</summary>
    public static readonly Error RequestedReportNotFound = Error.NotFound("conversations.report_requests.report_not_found", "The student has no such progress report.");

    public static readonly Error RequestedReportNotPublished = Error.Conflict("conversations.report_requests.not_published",
        "Only a published progress report answers a request.");

    public static readonly Error RequestedReportWithdrawn = Error.Conflict("conversations.report_requests.report_withdrawn", "The progress report was withdrawn.");

    public static readonly Error ReportAlreadyLinked = Error.Conflict("conversations.report_requests.already_linked",
        "The progress report is in this request already.");

    public static readonly Error ReportLinkNotFound = Error.NotFound("conversations.report_requests.link_not_found", "The progress report is not in this request.");

    public static readonly Error ResponseTimeNotAllowed = Error.Forbidden("conversations.response_time.not_allowed",
        "Only a Supervisor may read or set the response time.");

    /// <summary>Also the answer for a student who is not the caller's child, or not of a branch that they supervise.</summary>
    public static readonly Error StudentNotFound = Error.NotFound("conversations.questions.student_not_found", "The student was not found.");

    /// <summary>For a question that a Supervisor starts, like the next three.</summary>
    public static readonly Error StartingNotAllowed = Error.Forbidden("conversations.questions.starting_not_allowed",
        "Only a Supervisor may start a conversation with the guardians.");

    public static readonly Error StudentLeft = Error.Conflict("conversations.questions.student_left", "The student has left the school.");

    public static readonly Error GuardianPortalClosed = Error.Conflict("conversations.questions.portal_closed",
        "The Guardian portal is closed, so no guardian can read the conversation.");

    public static readonly Error NoGuardian = Error.Conflict("conversations.questions.no_guardian",
        "The student has no guardian who can sign in and read the conversation.");

    /// <summary>For a new question, a message in an existing conversation, and an edit or a delete. Only for a guardian
    /// with access to the student; everyone else gets <see cref="StudentNotFound"/> or <see cref="ConversationNotFound"/>.</summary>
    public static readonly Error BranchInactive = Error.Conflict("conversations.questions.branch_inactive",
        "The student's branch is deactivated. The student has to be moved to another branch first.");
}
