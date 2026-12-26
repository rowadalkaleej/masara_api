using Conversations.Domain.Core;

namespace Conversations.Domain.BranchInbox;

/// <summary>A member of the student's care team whom a Supervisor added to one conversation.</summary>
internal static class CareTeamMember
{
    /// <summary>What they take part with: told in-app, and without a part in moderation, presence or read marks.</summary>
    public static ParticipantRule Rule(ParticipantPermission permission) =>
        new(ParticipantSources.CareTeamMembers, permission, ParticipantNotification.InApp, ParticipantModeration.None);

    /// <summary>Whether someone who takes part as <paramref name="caller"/> adds and removes them: the Supervisors do.</summary>
    public static bool MayBeManagedBy(Participant caller) => caller.Source == ParticipantSources.Supervisors;
}
