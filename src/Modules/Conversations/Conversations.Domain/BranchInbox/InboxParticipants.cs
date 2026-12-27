using Conversations.Domain.Core;

namespace Conversations.Domain.BranchInbox;

/// <summary>Who takes part in a conversation of the branch inbox when it is opened, whatever its kind, and what each side may do.</summary>
internal static class InboxParticipants
{
    // Guardians come first: a Supervisor who is a guardian of the student takes part in it as a guardian. Those who
    // only read come after, so that one who is a Supervisor too can write; the Organization Administrators before the branch
    // readers, so that one who also manages the branch reads the audit.
    public static IReadOnlyList<ParticipantRule> Rules { get; } =
    [
        new(ParticipantSources.Guardians, ParticipantPermission.ReadAndWrite, ParticipantNotification.InAppAndMainChannel,
            ParticipantModeration.MessagesCanBeHidden,
            ParticipantVisibility.PresenceIsSeen | ParticipantVisibility.ReadingIsRecorded | ParticipantVisibility.NamedWhenTyping),
        new(ParticipantSources.Supervisors, ParticipantPermission.ReadAndWrite, ParticipantNotification.InApp,
            ParticipantModeration.HidesMessages | ParticipantModeration.ReadsAudit,
            ParticipantVisibility.SeesPresence | ParticipantVisibility.SeesReading),
        // The last two are never told about a message: see their sources.
        new(ParticipantSources.OrganizationAdministrators, ParticipantPermission.Read, ParticipantNotification.InApp,
            ParticipantModeration.ReadsAudit),
        new(ParticipantSources.BranchReaders, ParticipantPermission.Read, ParticipantNotification.InApp, ParticipantModeration.None),
    ];
}
