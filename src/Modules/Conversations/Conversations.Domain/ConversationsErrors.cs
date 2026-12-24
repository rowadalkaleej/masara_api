using SharedKernel;

namespace Conversations.Domain;

internal static class ConversationsErrors
{
    /// <summary>Also the answer to a user who takes no part in the conversation, so nobody learns that it exists.</summary>
    public static readonly Error ConversationNotFound = Error.NotFound("conversations.conversations.not_found", "The conversation was not found.");

    public static readonly Error ReadOnly = Error.Forbidden("conversations.conversations.read_only", "You may read this conversation but not write in it.");

    /// <summary>Also the answer for a student who is not the caller's child.</summary>
    public static readonly Error StudentNotFound = Error.NotFound("conversations.questions.student_not_found", "The student was not found.");
}
