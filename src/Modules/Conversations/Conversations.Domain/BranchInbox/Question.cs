using Conversations.Domain.Core;

namespace Conversations.Domain.BranchInbox;

/// <summary>The kind Question: who takes part in one, and what each side may do.</summary>
internal static class Question
{
    // Guardians come first: a Supervisor who is a guardian of the student takes part in it as a guardian. Organization
    // Administrators come last, so that one who is a Supervisor too can write.
    public static IReadOnlyList<ParticipantRule> Participants { get; } =
    [
        new(ParticipantSources.Guardians, ParticipantPermission.ReadAndWrite, ParticipantNotification.InAppAndMainChannel,
            ParticipantModeration.MessagesCanBeHidden,
            ParticipantVisibility.PresenceIsSeen | ParticipantVisibility.ReadingIsRecorded | ParticipantVisibility.NamedWhenTyping),
        new(ParticipantSources.Supervisors, ParticipantPermission.ReadAndWrite, ParticipantNotification.InApp,
            ParticipantModeration.HidesMessages | ParticipantModeration.ReadsAudit,
            ParticipantVisibility.SeesPresence | ParticipantVisibility.SeesReading),
        // Never told about a message: see their source.
        new(ParticipantSources.OrganizationAdministrators, ParticipantPermission.Read, ParticipantNotification.InApp,
            ParticipantModeration.ReadsAudit),
    ];
}
