using BuildingBlocks;

namespace Conversations.Contracts;

/// <summary>
/// The Conversations module owns no permission code. Who takes part follows from who the user is (a guardian with
/// access to the student, a Supervisor of the student's branch, the Head Supervisor); administrators, who hold every
/// code there is, take no part in conversations.
/// </summary>
public static class ConversationsPermissions
{
    public const string Module = "conversations";

    public static IReadOnlyList<PermissionDefinition> All { get; } = [];
}
