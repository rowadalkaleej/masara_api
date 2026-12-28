using BuildingBlocks.Messaging;

namespace Configuration.Contracts.Settings;

/// <summary>Whether the Guardian portal is closed for every guardian. It says nothing about who is one.</summary>
public interface IGuardianPortal
{
    /// <summary>Read from the database once in a scope, so that closing it applies to the next request.</summary>
    Task<bool> IsClosedAsync(CancellationToken ct = default);
}

/// <summary>The setting as those who change it see it (<c>configuration.guardian_portal.manage</c>).</summary>
public sealed record GetGuardianPortalQuery : IQuery<GuardianPortalDetails>;

/// <summary>Null in <paramref name="ChangedAt"/> and the names: nobody ever closed it.</summary>
public sealed record GuardianPortalDetails(
    bool IsClosed, string? NoteAr, string? NoteEn, DateTimeOffset? ChangedAt, string? ChangedByName, string? ChangedByNameEn);

/// <summary>Closes it, or replaces the note when it is closed already. The answer is what applies then. The notes are plain text, and shown to people who are not
/// signed in.</summary>
public sealed record CloseGuardianPortalCommand(string? NoteAr, string? NoteEn) : ICommand<GuardianPortalDetails>;

/// <summary>Replaces the note while it is closed. It never closes it: when somebody opened it meanwhile, this is refused.</summary>
public sealed record ChangeGuardianPortalNoteCommand(string? NoteAr, string? NoteEn) : ICommand<GuardianPortalDetails>;

/// <summary>Opens it. The notes are gone then.</summary>
public sealed record OpenGuardianPortalCommand : ICommand<GuardianPortalDetails>;

/// <summary>What anyone is told, signed in or not.</summary>
public sealed record GetGuardianPortalNoticeQuery : IQuery<GuardianPortalNotice>;

public sealed record GuardianPortalNotice(bool IsClosed, string? NoteAr, string? NoteEn);
