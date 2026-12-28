namespace Iep.Domain.Sessions;

/// <summary>Why the planned date of a session can no longer hold (glossary: Needs rescheduling). It is worked out from what is true now and never stored, so a
/// session no longer needs it once the last of its reasons is over. Sent by name.</summary>
internal enum ReschedulingReason
{
    /// <summary>The day became a Day off.</summary>
    DayOff,

    /// <summary>Who holds it is marked absent.</summary>
    StaffAbsent,

    /// <summary>Its IEP ends before it, with the days of grace.</summary>
    AfterEnd,

    /// <summary>Who holds it is no longer on the care team, or does not work in the branch of the student.</summary>
    StaffLeft,

    /// <summary>It came to another person, and with it their day or that of its Room is longer than the school day.</summary>
    DayFull,
}
