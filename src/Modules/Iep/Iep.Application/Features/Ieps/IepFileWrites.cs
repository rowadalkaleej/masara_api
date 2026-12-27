using BuildingBlocks;
using BuildingBlocks.Files;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>What a kind of file is called, and how it is refused.</summary>
/// <param name="Unnamed">The name of a file that was sent without one.</param>
/// <param name="Field">Of its change in the history.</param>
internal sealed record IepFileKind(string Unnamed, string Field, IepHistoryKind Attached, int MaxBytes, Error TooLarge, Error WrongType);

/// <summary>Attaches a file to an IEP. The type is read from the content, never from the file name. The file there is stays as
/// history.</summary>
internal sealed class IepFileWrites(IepDbContext db, IepEditWrites edits, IFileStorage files, TimeProvider clock)
{
    public async Task<Result<IepItem>> AttachAsync<TFile>(IepToChange edit, string? fileName, byte[] content, IepFileKind kind, CancellationToken ct)
        where TFile : IepFile, new()
    {
        Result<string> type = Uploads.DocumentTypeOf(content, kind.MaxBytes, kind.TooLarge, kind.WrongType);
        if (type.IsFailure)
        {
            return type.Error;
        }

        // Saved first, because an IEP has one current file of the kind at a time.
        DateTimeOffset now = clock.GetUtcNow();
        Guid iepId = edit.Iep.Id;
        TFile? current = await db.Set<TFile>().SingleOrDefaultAsync(f => f.IepId == iepId && f.ReplacedAt == null, ct);
        current?.Replace(now);
        await db.SaveChangesAsync(ct);

        string name = Uploads.NameOf(fileName, kind.Unnamed, IepFile.FileNameMaxLength);
        IReadOnlyList<IepChange> changes = [new IepChange(kind.Field, IepValue.Of(current?.FileName), IepValue.Of(name))];
        return await files.SaveWithAsync(content, type.Value!, key =>
        {
            TFile file = new();
            file.Attach(iepId, name, type.Value!, content.LongLength, key, edits.UserId, now);
            db.Add(file);
            return edits.SaveAsync(edit, kind.Attached, edit.Iep.Changed(changes, now), now, ct);
        }, ct);
    }
}

/// <summary>Serves a file of an IEP and logs who opened it, the log first. Every reader of the IEP opens the one it has now; for anyone but
/// the Supervisors there is no earlier one, and no log.</summary>
internal sealed class IepFileReads(IepDbContext db, IepAccess access, IFileStorage files, ICurrentUser user, TimeProvider clock)
{
    /// <param name="opening">The row of the log, by whom and when.</param>
    public async Task<Result<(Stream Content, TFile File)>> OpenAsync<TFile>(
        Guid iepId, Guid fileId, Func<Guid, DateTimeOffset, object> opening, Error notFound, CancellationToken ct)
        where TFile : IepFile
    {
        IepRight right = (await access.ToIepAsync(iepId, ct)).Right;
        if (right == IepRight.None)
        {
            return IepErrors.IepNotFound;
        }

        bool supervises = right == IepRight.Change;
        TFile? file = await db.Set<TFile>().AsNoTracking().SingleOrDefaultAsync(
            f => f.Id == fileId && f.IepId == iepId && (supervises || f.ReplacedAt == null), ct);
        return file is not null
            && await db.OpenLoggedAsync(files, opening(user.UserId ?? Guid.Empty, clock.GetUtcNow()), file.StorageKey, ct) is { } content
                ? (content, file)
                : notFound;
    }

    /// <summary>Why the caller does not read the log of the file; null for a Supervisor when the IEP has it.</summary>
    public async Task<Error?> RefusalOfLogAsync<TFile>(Guid iepId, Guid fileId, Error notFound, CancellationToken ct)
        where TFile : IepFile
    {
        IepRight right = (await access.ToIepAsync(iepId, ct)).Right;
        return right == IepRight.None ? IepErrors.IepNotFound
            : right == IepRight.Change && await db.Set<TFile>().AnyAsync(f => f.Id == fileId && f.IepId == iepId, ct) ? null
            : notFound;
    }
}
