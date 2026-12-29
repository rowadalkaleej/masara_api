using System.Linq.Expressions;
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
internal sealed record IepFileKind(string Unnamed, string Field, IepHistoryKind Attached, Error TooLarge, Error WrongType);

/// <summary>The part of an IEP that a file is of, when the IEP has more than one of the kind.</summary>
/// <param name="Has">Whether a file is of this part.</param>
/// <param name="New">An empty row for it.</param>
/// <param name="Name">What the history calls the part.</param>
internal sealed record IepFilePlace<TFile>(Expression<Func<TFile, bool>> Has, Func<TFile> New, IepValue Name);

/// <summary>Attaches a file to an IEP. The type is read from the content, never from the file name. The file there is stays as
/// history.</summary>
internal sealed class IepFileWrites(IepDbContext db, IepEditWrites edits, UncommittedFiles files, TimeProvider clock)
{
    /// <param name="place">Null for a file of the IEP as a whole.</param>
    public async Task<Result<IepItem>> AttachAsync<TFile>(
        IepToChange edit, string? fileName, byte[] content, IepFileKind kind, CancellationToken ct, IepFilePlace<TFile>? place = null)
        where TFile : IepFile, new()
    {
        Result<string> type = Uploads.DocumentTypeOf(content, IepFileItem.MaxBytes, kind.TooLarge, kind.WrongType);
        if (type.IsFailure)
        {
            return type.Error;
        }

        // Saved first, because there is one current file at a time.
        DateTimeOffset now = clock.GetUtcNow();
        Guid iepId = edit.Iep.Id;
        IQueryable<TFile> inUse = db.Set<TFile>().Where(f => f.IepId == iepId && f.ReplacedAt == null);
        TFile? current = await (place is null ? inUse : inUse.Where(place.Has)).SingleOrDefaultAsync(ct);
        current?.Replace(now);
        await db.SaveChangesAsync(ct);

        string name = Uploads.NameOf(fileName, kind.Unnamed, IepFile.FileNameMaxLength);
        IReadOnlyList<IepChange> changes = [new IepChange(kind.Field, IepValue.Of(current?.FileName), IepValue.Of(name), place?.Name)];
        return await files.SaveWithAsync(content, type.Value!, key =>
        {
            TFile file = place?.New() ?? new TFile();
            file.Attach(iepId, name, type.Value!, content.LongLength, key, edits.UserId, now);
            db.Add(file);
            return edits.SaveAsync(edit, kind.Attached, edit.Iep.Changed(changes, now), now, ct);
        }, ct);
    }
}

/// <summary>Serves a file of an IEP and logs who opened it, the log first. Every reader of the IEP opens the one that is there now; for anyone
/// but the Supervisors there is no earlier one, and no log.</summary>
internal sealed class IepFileReads(IepDbContext db, IepAccess access, IepReads ieps, IFileStorage files, ICurrentUser user, TimeProvider clock)
{
    public async Task<Result<IepFileContent>> OpenAsync<TFile, TOpening>(Guid iepId, Guid fileId, Error notFound, CancellationToken ct)
        where TFile : IepFile
        where TOpening : IepFileOpening, new()
    {
        IepRight right = (await access.ToIepAsync(iepId, ct)).Right;
        if (right == IepRight.None)
        {
            return IepErrors.IepNotFound;
        }

        bool supervises = right == IepRight.Change;
        TFile? file = await db.Set<TFile>().AsNoTracking().SingleOrDefaultAsync(
            f => f.Id == fileId && f.IepId == iepId && (supervises || f.ReplacedAt == null), ct);
        if (file is null)
        {
            return notFound;
        }

        TOpening opening = new();
        opening.Log(fileId, user.UserId ?? Guid.Empty, clock.GetUtcNow());
        return await db.OpenLoggedAsync(files, opening, file.StorageKey, ct) is { } content
            ? new IepFileContent(content, file.ContentType, file.FileName)
            : notFound;
    }

    /// <summary>The log of the file, the newest first, for a Supervisor.</summary>
    public async Task<Result<IReadOnlyList<IepFileOpeningItem>>> OpeningsAsync<TFile, TOpening>(Guid iepId, Guid fileId, Error notFound, CancellationToken ct)
        where TFile : IepFile
        where TOpening : IepFileOpening
    {
        IepRight right = (await access.ToIepAsync(iepId, ct)).Right;
        if (right != IepRight.Change || !await db.Set<TFile>().AnyAsync(f => f.Id == fileId && f.IepId == iepId, ct))
        {
            return right == IepRight.None ? IepErrors.IepNotFound : notFound;
        }

        List<TOpening> openings = await db.Set<TOpening>().AsNoTracking().Where(o => o.FileId == fileId)
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(openings.Select(o => o.OpenedBy), ct);
        return openings.ConvertAll(o => new IepFileOpeningItem(people[o.OpenedBy], o.OpenedAt));
    }

    /// <summary>The one that is there now, and those before it, the newest first.</summary>
    /// <param name="files">Those of one kind and place that the caller may open.</param>
    /// <param name="supervises">Without it the earlier ones are null, because the caller may not open them.</param>
    public static (IepFileItem? Current, IReadOnlyList<IepFileItem>? Earlier) ItemsOf(
        IEnumerable<IepFile> files, bool supervises, IReadOnlyDictionary<Guid, IepPerson> people)
    {
        IepFile[] all = [.. files.OrderByDescending(f => f.AttachedAt).ThenByDescending(f => f.Id)];
        return (
            all.Where(f => f.ReplacedAt is null).Select(ItemOf).SingleOrDefault(),
            supervises ? [.. all.Where(f => f.ReplacedAt is not null).Select(ItemOf)] : null);

        IepFileItem ItemOf(IepFile f) => new(f.Id, f.FileName, f.ContentType, f.SizeBytes, people[f.AttachedBy], f.AttachedAt, f.ReplacedAt);
    }
}
