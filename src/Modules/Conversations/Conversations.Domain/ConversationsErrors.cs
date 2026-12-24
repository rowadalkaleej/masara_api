using SharedKernel;

namespace Conversations.Domain;

internal static class ConversationsErrors
{
    /// <summary>Also the answer to a user who takes no part in the conversation, so nobody learns that it exists.</summary>
    public static readonly Error ConversationNotFound = Error.NotFound("conversations.conversations.not_found", "The conversation was not found.");

    public static readonly Error ReadOnly = Error.Forbidden("conversations.conversations.read_only", "You may read this conversation but not write in it.");

    /// <summary>Also the answer for a student who is not the caller's child.</summary>
    public static readonly Error StudentNotFound = Error.NotFound("conversations.questions.student_not_found", "The student was not found.");

    /// <summary>For a new question and for a message in an existing conversation. Only for a guardian with access to the
    /// student; everyone else gets <see cref="StudentNotFound"/> or <see cref="ConversationNotFound"/>.</summary>
    public static readonly Error BranchInactive = Error.Conflict("conversations.questions.branch_inactive",
        "The student's branch is deactivated. The student has to be moved to another branch before a question can be asked.");
}
