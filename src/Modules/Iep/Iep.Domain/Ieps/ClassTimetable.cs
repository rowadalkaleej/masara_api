namespace Iep.Domain.Ieps;

/// <summary>The timetable of the student's regular class.</summary>
internal sealed class ClassTimetable : IepFile;

/// <summary>Somebody opened the file. A log.</summary>
internal sealed class ClassTimetableOpening
{
    private ClassTimetableOpening()
    {
    }

    public Guid Id { get; private set; }
    public Guid ClassTimetableId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }

    public static ClassTimetableOpening Of(Guid classTimetableId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ClassTimetableId = classTimetableId,
        OpenedBy = by,
        OpenedAt = now,
    };
}
