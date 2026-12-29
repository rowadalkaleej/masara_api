using BuildingBlocks;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>What a session asks, its files and what became of them, as the API shows them. The empty one is for who may not read what is in it.</summary>
internal sealed record FormAndFiles(
    IReadOnlyList<IepSessionQuestion> Questions, IReadOnlyList<IepRequiredFile> RequiredFiles, IReadOnlyList<IepSessionFile> Files,
    IReadOnlyList<IepSessionFileRemoval> Removals, IReadOnlyList<string> Missing)
{
    public static readonly FormAndFiles Hidden = new([], [], [], [], []);
}

internal sealed class SessionFileReads(
    IepDbContext db, SessionFormReads forms, IepReads ieps, IFileStorage storage, ICurrentUser user, TimeProvider clock)
{
    /// <param name="session">With its results and answers.</param>
    /// <param name="rights">Of somebody who reads what is in it.</param>
    public async Task<FormAndFiles> OfAsync(Session session, IndividualPlan iep, StudentIepRights rights, CancellationToken ct)
    {
        (AskedOfSession asked, IReadOnlyList<SessionFile> files) = await forms.OfAsync(session, iep.Id, ct);
        List<SessionFileRemoval> removals = await db.SessionFileRemovals.AsNoTracking().Where(r => r.SessionId == session.Id)
            .OrderByDescending(r => r.MadeAt).ThenByDescending(r => r.Id).ToListAsync(ct);
        Dictionary<Guid, string> kept = rights.Right != IepRight.Change ? []
            : await db.SessionFiles.Where(f => f.SessionId == session.Id && f.RemovedAt != null).ToDictionaryAsync(f => f.Id, f => f.FileName, ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(
            files.Select(f => (Guid?)f.AddedBy).Concat(removals.SelectMany(r => new[] { r.MadeBy, r.DecidedBy })).OfType<Guid>(), ct);
        bool isActive = iep.Status == IepStatus.Active;
        bool supervises = isActive && rights.Right == IepRight.Change;
        HashSet<Guid> waiting = [.. removals.Where(r => r.Status == SessionChangeStatus.Waiting).Select(r => r.FileId)];
        return new FormAndFiles(
            [.. asked.Questions.Select(q => SessionFormReads.ItemOf(q, session, asked))],
            [.. asked.Files.Select(f => new IepRequiredFile(f.ById, f.Kind.ToString(), f.IsMissing, CanRemove: supervises && f.ById is not null))],
            [.. files.Select(ItemOf)],
            [
                .. removals.Select(r => new IepSessionFileRemoval(
                    r.Id, r.FileId, r.Status == SessionChangeStatus.Rejected ? null : kept.GetValueOrDefault(r.FileId), r.Kind.ToString(), r.Status.ToString(), people[r.MadeBy], r.MadeAt, r.Reason, r.DecidedBy is { } by ? people[by] : null, r.DecidedAt,
                    r.RejectReason, r.RejectCode?.ToString(), CanDecide: supervises && r.Status == SessionChangeStatus.Waiting)),
            ],
            [.. session.MissingWith(asked).Select(m => m.ToString())]);

        IepSessionFile ItemOf(SessionFile f)
        {
            // A Supervisor who removes one that somebody wants to go accepts that, so it needs no other reason.
            bool isProposed = waiting.Contains(f.Id);
            bool canRemove = isActive && MayRemove(rights, session, f, user.UserId) && (supervises || !isProposed);
            return new IepSessionFile(
                f.Id, f.Kind.ToString(), f.FileName, f.ContentType, f.SizeBytes, people[f.AddedBy], f.AddedAt, f.IsAddedAfterSigning, f.IsShownToGuardians, canRemove,
                !canRemove || !session.IsSigned || isProposed ? null : supervises ? "Reason" : "Decision", CanShow: rights.Right == IepRight.Change && !session.WasHeldInGroup);
        }
    }

    /// <summary>A Supervisor any file, and who may record the session those that they added.</summary>
    public static bool MayRemove(StudentIepRights rights, Session session, SessionFile file, Guid? userId) =>
        rights.Right == IepRight.Change || rights.MayRecord(session) && file.AddedBy == userId;

    /// <summary>The content of a file, with a line in its log.</summary>
    /// <param name="studentId">Whose session it is.</param>
    public async Task<Result<IepFileContent>> OpenAsync(SessionFile file, Guid studentId, CancellationToken ct)
    {
        var opening = SessionFileOpening.Of(file, studentId, user.UserId ?? Guid.Empty, clock.GetUtcNow());
        return await db.OpenLoggedAsync(storage, opening, file.StorageKey, ct) is { } content
            ? new IepFileContent(content, file.ContentType, file.FileName)
            : IepErrors.SessionFileNotFound;
    }

    /// <summary>What the guardians may see of the files, while they read the sessions of the IEP: those that a Supervisor shows, of a session that they read
    /// and that was not held in a group. The one place for it.</summary>
    public IQueryable<SessionFile> SeenByGuardians(Guid iepId) => db.SessionFiles.Where(SessionFile.IsThere).Where(f => f.IsShownToGuardians
        && db.Sessions.OfIep(db, iepId).Where(Session.ReadByGuardians).Any(s => s.Id == f.SessionId && !s.WasHeldInGroup));
}

internal sealed class OpenSessionFileHandler(IepDbContext db, IepAccess access, SessionRecordReads records, SessionFileReads files)
    : ICommandHandler<OpenSessionFileCommand, IepFileContent>
{
    public async Task<Result<IepFileContent>> HandleAsync(OpenSessionFileCommand command, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(await records.IepOfAsync(command.SessionId, ct), ct);
        if (rights.Right == IepRight.None || await db.Sessions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == command.SessionId, ct) is not { } session)
        {
            return IepErrors.SessionNotFound;
        }

        // Of a Draft that the caller does not read, not even that it has a file. One that was removed is there for who may change the IEP.
        return !SessionReads.IsHidden(session, rights)
            && await db.SessionFiles.AsNoTracking().SingleOrDefaultAsync(f => f.Id == command.FileId && f.SessionId == session.Id
                && (f.RemovedAt == null || rights.Right == IepRight.Change), ct) is { } file
                ? await files.OpenAsync(file, rights.Student!.Id, ct)
                : IepErrors.SessionFileNotFound;
    }
}

/// <summary>Also of a file that was removed.</summary>
internal sealed class ListSessionFileOpeningsHandler(IepDbContext db, IepAccess access, SessionRecordReads records, IepReads ieps)
    : IQueryHandler<ListSessionFileOpeningsQuery, IReadOnlyList<IepFileOpeningItem>>
{
    public async Task<Result<IReadOnlyList<IepFileOpeningItem>>> HandleAsync(ListSessionFileOpeningsQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(await records.IepOfAsync(query.SessionId, ct), ct);
        if (rights.Right != IepRight.Change)
        {
            return rights.Right == IepRight.None ? IepErrors.SessionNotFound : IepErrors.SessionFileNotFound;
        }

        List<SessionFileOpening> openings = await db.SessionFileOpenings.AsNoTracking().Where(o => o.FileId == query.FileId && o.SessionId == query.SessionId)
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id).ToListAsync(ct);
        if (openings.Count == 0 && !await db.SessionFiles.AnyAsync(f => f.Id == query.FileId && f.SessionId == query.SessionId, ct)
            && !await db.SessionFileRemovals.AnyAsync(r => r.FileId == query.FileId && r.SessionId == query.SessionId, ct))
        {
            return IepErrors.SessionFileNotFound;
        }

        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(openings.Select(o => o.OpenedBy), ct);
        return openings.ConvertAll(o => new IepFileOpeningItem(people[o.OpenedBy], o.OpenedAt));
    }
}

/// <summary>For the same people as the sessions, and by the same rule: what they are not shown is as if it were not there.</summary>
internal sealed class OpenGuardianSessionFileHandler(IepAccess access, GuardianIepReads ieps, SessionFileReads files)
    : ICommandHandler<OpenGuardianSessionFileCommand, IepFileContent>
{
    public async Task<Result<IepFileContent>> HandleAsync(OpenGuardianSessionFileCommand command, CancellationToken ct = default)
    {
        if (await access.OwnChildAsync(command.StudentId, ct) is not { } student)
        {
            return IepErrors.StudentNotFound;
        }

        if ((await ieps.SeenAsync(student.Id, ct)).SingleOrDefault(i => i.Id == command.IepId) is not { } iep)
        {
            return IepErrors.IepNotFound;
        }

        return GuardianPart.ShowsSessions(iep) && await files.SeenByGuardians(iep.Id).SingleOrDefaultAsync(f => f.Id == command.FileId, ct) is { } file
            ? await files.OpenAsync(file, student.Id, ct)
            : IepErrors.SessionFileNotFound;
    }
}
