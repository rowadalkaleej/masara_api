namespace Iep.Domain.Ieps;

/// <summary>Up to when a teacher of the student's group has seen the accommodations of an IEP. One row for each teacher and IEP. What is
/// newer is marked for them, and without a row all of it is new.</summary>
internal sealed class AccommodationLook
{
    // The values that say what is new. The names are sent.
    public const string New = "New";
    public const string Changed = "Changed";

    private AccommodationLook()
    {
    }

    public Guid IepId { get; private set; }

    /// <summary>The user who looked.</summary>
    public Guid TeacherId { get; private set; }

    /// <summary>The last news among the accommodations that they were shown, and not the moment they looked: what changed in between was not
    /// on their screen.</summary>
    public DateTimeOffset SeenUpTo { get; private set; }

    /// <param name="seenUpTo">Null when they never looked.</param>
    /// <returns>Null when it is as they saw it.</returns>
    public static string? MarkOf(IepAccommodation accommodation, DateTimeOffset? seenUpTo) =>
        seenUpTo is not { } seen || accommodation.AddedAt > seen ? New : accommodation.ChangedAt > seen ? Changed : null;
}
