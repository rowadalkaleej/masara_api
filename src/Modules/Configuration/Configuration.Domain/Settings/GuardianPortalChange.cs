using SharedKernel;

namespace Configuration.Domain.Settings;

/// <summary>One change of the Guardian portal (<c>configuration.guardian_portal_changes</c>). The newest one applies; without any it is
/// open. A row is only ever added, so each one is in the shared audit trail with all it says, also when it changes nothing.</summary>
internal sealed class GuardianPortalChange : IAuditable
{
    public const string Closed = "Closed";
    public const string NoteChanged = "NoteChanged";
    public const string Opened = "Opened";

    public const int NoteMaxLength = 500;

    // EF Core.
    private GuardianPortalChange()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The order of the changes, given by the database: the clocks of two hosts differ.</summary>
    public long Number { get; private set; }

    /// <summary><see cref="Closed"/>, <see cref="NoteChanged"/> while it stays closed, or <see cref="Opened"/>.</summary>
    public string Change { get; private set; } = Opened;

    public string? NoteAr { get; private set; }
    public string? NoteEn { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }
    public Guid? ChangedBy { get; private set; }

    public bool IsClosed => Change != Opened;

    /// <param name="current">What applies until now.</param>
    public static GuardianPortalChange Close(GuardianPortalChange? current, string? noteAr, string? noteEn, Guid? by, DateTimeOffset now)
    {
        (string? ar, string? en) = (Text(noteAr), Text(noteEn));
        bool isOtherNote = current is { IsClosed: true } && (current.NoteAr, current.NoteEn) != (ar, en);
        return new() { Id = Guid.CreateVersion7(now), Change = isOtherNote ? NoteChanged : Closed, NoteAr = ar, NoteEn = en, ChangedAt = now, ChangedBy = by };
    }

    /// <summary>The note alone. The same note gives back <paramref name="current"/>: there is nothing to add.</summary>
    public static Result<GuardianPortalChange> ChangeNote(GuardianPortalChange? current, string? noteAr, string? noteEn, Guid? by, DateTimeOffset now)
    {
        if (current is not { IsClosed: true })
        {
            return ConfigurationErrors.GuardianPortalNotClosed;
        }

        GuardianPortalChange next = Close(current, noteAr, noteEn, by, now);
        return next.Change == NoteChanged ? next : current;
    }

    public static GuardianPortalChange Open(Guid? by, DateTimeOffset now) => new() { Id = Guid.CreateVersion7(now), ChangedAt = now, ChangedBy = by };

    private static string? Text(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();
}
