using Conversations.Domain.Core;

namespace Conversations.Domain.BranchInbox;

/// <summary>The kind Question: who takes part in one.</summary>
internal static class Question
{
    // Guardians come first: a Supervisor who is a guardian of the student takes part in it as a guardian.
    public static IReadOnlyList<ParticipantRule> Participants { get; } =
    [
        new(ParticipantSources.Guardians, ParticipantPermission.ReadAndWrite, ParticipantNotification.InAppAndMainChannel),
        new(ParticipantSources.Supervisors, ParticipantPermission.ReadAndWrite, ParticipantNotification.InApp),
    ];
}
