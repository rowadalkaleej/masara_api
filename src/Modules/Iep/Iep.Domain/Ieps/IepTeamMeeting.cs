using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>The one meeting about an IEP that a Supervisor can record (glossary: Team meeting). Nothing needs it.</summary>
internal sealed class IepTeamMeeting : IAuditable
{
    public const int AttendeesMaxLength = 1000;

    private IepTeamMeeting()
    {
    }

    public Guid IepId { get; private set; }
    public DateOnly HeldOn { get; private set; }

    /// <summary>A text, because some of them can be from outside.</summary>
    [AuditIgnore]
    public string Attendees { get; private set; } = string.Empty;

    /// <summary>Who recorded it first. The history says who corrected it.</summary>
    public Guid RecordedBy { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }

    public static IepTeamMeeting Of(Guid iepId, DateOnly heldOn, string attendees, Guid by, DateTimeOffset now) => new()
    {
        IepId = iepId,
        HeldOn = heldOn,
        Attendees = attendees,
        RecordedBy = by,
        RecordedAt = now,
    };

    public void Correct(DateOnly heldOn, string attendees) => (HeldOn, Attendees) = (heldOn, attendees);

    /// <summary>The values as the history shows them.</summary>
    /// <param name="meeting">Null while none was recorded.</param>
    public static IReadOnlyList<ServiceValue> ValuesOf(IepTeamMeeting? meeting) =>
        [ServiceValue.Of("heldOn", meeting?.HeldOn), ServiceValue.Of("attendees", meeting?.Attendees)];
}

/// <summary>The signed copy of the team meeting.</summary>
internal sealed class MeetingCopy : IepFile;

/// <summary>Somebody opened the file. A log.</summary>
internal sealed class MeetingCopyOpening
{
    private MeetingCopyOpening()
    {
    }

    public Guid Id { get; private set; }
    public Guid MeetingCopyId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }

    public static MeetingCopyOpening Of(Guid meetingCopyId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        MeetingCopyId = meetingCopyId,
        OpenedBy = by,
        OpenedAt = now,
    };
}
