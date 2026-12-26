using BuildingBlocks;

namespace Conversations.Contracts;

/// <summary>
/// The Conversations module owns no permission code. Who takes part follows from who the user is (a guardian with
/// access to the student, a Supervisor of the student's branch, the Head Supervisor, a care team member whom one of them added;
/// and, only reading, an Organization Administrator and the Branch Managers and Academic Coordinators of the student's branch). No code could say so: the
/// Platform Administrator holds every one and reads no conversation.
/// </summary>
public static class ConversationsPermissions
{
    public const string Module = "conversations";

    public static IReadOnlyList<PermissionDefinition> All { get; } = [];
}
