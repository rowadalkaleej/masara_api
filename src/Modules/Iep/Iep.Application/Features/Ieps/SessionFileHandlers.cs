using BuildingBlocks.Behaviors;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>Which content a file of each kind has. What it is says the content, never the name alone. How large it is at most says
/// <see cref="FileSizeLimits"/>.</summary>
internal static class SessionFileRules
{
    public static IRuleBuilderOptions<T, string?> IsSessionFileKind<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().Must(k => string.IsNullOrEmpty(k) || Enum.GetNames<SessionFileKind>().Contains(k)).WithErrorCode(ValidationErrorCodes.Invalid);

    /// <summary>The content type, or why the file is refused.</summary>
    public static async Task<Result<string>> TypeOfAsync(SessionFileKind kind, string fileName, long size, Stream content, CancellationToken ct)
    {
        FileFormat format = kind switch
        {
            SessionFileKind.Audio => FileFormat.Audio,
            SessionFileKind.Video => FileFormat.Video,
            SessionFileKind.Photo => FileFormat.Image,
            _ => FileFormat.Document,
        };
        if (size > FileSizeLimits.MaxBytes(format))
        {
            return IepErrors.SessionFileTooLarge.WithExtension("maxBytes", FileSizeLimits.MaxBytes(format));
        }

        byte[] header = new byte[FileSizeLimits.HeaderLength];
        int read = await content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
        string? type = FileSizeLimits.Detect(header.AsSpan(0, read), fileName) is var (found, itsFormat) ? itsFormat == format ? found : null
            : kind == SessionFileKind.ReportFile ? OfficeContentSniffer.Detect(content) : null;
        content.Position = 0;
        return type is null ? IepErrors.SessionFileType : type;
    }
}

internal sealed class AddSessionFileValidator : AbstractValidator<AddSessionFileCommand>
{
    public AddSessionFileValidator()
    {
        RuleFor(c => c.Kind).IsSessionFileKind();
        RuleFor(c => c.Content).NotNull().OverridePropertyName("file");
    }
}

/// <summary>The record and its version stay as they are, and so does the status: an Incomplete session is completed by hand.</summary>
internal sealed class AddSessionFileHandler(IepDbContext db, SessionEditWrites edits, UncommittedFiles storage, TimeProvider clock)
    : ICommandHandler<AddSessionFileCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(AddSessionFileCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, null, s => s.FileRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        SessionFileKind kind = Enum.Parse<SessionFileKind>(command.Kind!);
        string sent = command.FileName ?? string.Empty;
        Result<string> type = await SessionFileRules.TypeOfAsync(kind, sent, command.Size, command.Content!, ct);
        if (type.IsFailure)
        {
            return type.Error;
        }

        string name = Uploads.NameFor(sent, type.Value!, IepFile.FileNameMaxLength);
        return await storage.SaveWithAsync(command.Content!, type.Value!, key =>
        {
            db.SessionFiles.Add(SessionFile.Of(found.Value!.Session, kind, name, type.Value!, command.Size, key, edits.UserId, clock.GetUtcNow()));
            return edits.SaveAsync(found.Value, ct);
        }, ct);
    }
}

// ---- removing one

/// <summary>What removing a file at once and deciding on a proposal share.</summary>
internal sealed class SessionFileWrites(IepDbContext db, SessionEditWrites edits, IFileStorage storage, AfterCommit afterCommit)
{
    /// <summary>For one of a session that is not signed: its row goes with what is saved next, and its content once that is committed. Who opened it stays known.</summary>
    public void Delete(SessionFile file)
    {
        db.SessionFiles.Remove(file);
        afterCommit.Add(() => storage.DeleteAsync(file.StorageKey, CancellationToken.None));
    }

    /// <summary>A proposal that waits, with its session, for who may change the IEP.</summary>
    public async Task<Result<(SessionToChange Found, SessionFileRemoval Removal)>> FindWaitingAsync(Guid sessionId, Guid removalId, CancellationToken ct)
    {
        Result<SessionToChange> found = await edits.FindToChangeAsync(sessionId, null, _ => null, alsoEnded: false, ct);
        return found.IsFailure ? found.Error
            : await db.SessionFileRemovals.SingleOrDefaultAsync(r => r.Id == removalId && r.SessionId == sessionId, ct) is not { } removal
                ? IepErrors.SessionFileRemovalNotFound
            : removal.Status != SessionChangeStatus.Waiting ? IepErrors.SessionFileRemovalNotWaiting
            : (found.Value!, removal);
    }

    /// <summary>The session stays as it is, also a Complete one that required the file: the Supervisor decided that it goes.</summary>
    public async Task<IepSessionRecord> AcceptAsync(SessionToChange found, SessionFileRemoval removal, SessionFile file, DateTimeOffset now, CancellationToken ct)
    {
        removal.Accept(edits.UserId, now);
        file.Remove(edits.UserId, now);
        TellDecided(found, removal, now);
        await LogAsync(found, IepHistoryKind.SessionFileRemoved, removal.Kind, null, removal.Reason, ct);
        return await edits.SaveAsync(found, ct);
    }

    /// <summary>Tells who proposed it, and that nobody has to decide any more.</summary>
    public void TellDecided(SessionToChange found, SessionFileRemoval removal, DateTimeOffset now) => edits.Tell(new SessionFileRemovalDecided(
        Guid.CreateVersion7(), now, found.On.Iep.Id, found.On.Iep.StudentId, found.Session.Id, removal.Id, edits.UserId));

    /// <summary>A line that says of which kind the file is or was. Its name can say something about the student.</summary>
    public Task LogAsync(SessionToChange found, IepHistoryKind kind, SessionFileKind? before, SessionFileKind? after, string? reason, CancellationToken ct) =>
        edits.LogOfContentAsync(
            found, kind,
            [
                new IepChange("fileKind", IepValue.Of(before?.ToString()), IepValue.Of(after?.ToString())),
                .. reason is null ? Array.Empty<IepChange>() : [new IepChange("reason", null, IepValue.Of(reason))],
            ], ct);
}

internal sealed class RemoveSessionFileValidator : AbstractValidator<RemoveSessionFileCommand>
{
    public RemoveSessionFileValidator() => RuleFor(c => c.Reason).MaximumLength(Written.NoteMaxLength);
}

/// <summary>Before the signature nobody else has read the session, so a file goes without a trace. After it, it is hidden, as a change of a Complete session is made.</summary>
internal sealed class RemoveSessionFileHandler(IepDbContext db, SessionEditWrites edits, SessionFileWrites files, TimeProvider clock)
    : ICommandHandler<RemoveSessionFileCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(RemoveSessionFileCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, null, _ => null, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Session session, ServiceOnIep on, StudentIepRights rights, _) = found.Value!;
        if (await db.SessionFiles.Where(SessionFile.IsThere).SingleOrDefaultAsync(f => f.Id == command.FileId && f.SessionId == session.Id, ct) is not { } file)
        {
            return IepErrors.SessionFileNotFound;
        }

        if (!SessionFileReads.MayRemove(rights, session, file, edits.UserId))
        {
            return IepErrors.SessionFileNotYours;
        }

        if (!session.IsSigned)
        {
            files.Delete(file);
            return await edits.SaveAsync(found.Value!, ct);
        }

        DateTimeOffset now = clock.GetUtcNow();
        bool atOnce = rights.Right == IepRight.Change;
        if (await db.SessionFileRemovals.SingleOrDefaultAsync(r => r.FileId == file.Id && r.Status == SessionChangeStatus.Waiting, ct) is { } waiting)
        {
            return atOnce ? await files.AcceptAsync(found.Value!, waiting, file, now, ct) : IepErrors.SessionFileRemovalWaits;
        }

        if (Written.OrNull(command.Reason) is not { } reason)
        {
            return IepErrors.SessionFileReasonNeeded;
        }

        var removal = SessionFileRemoval.Of(file, atOnce ? SessionChangeStatus.Applied : SessionChangeStatus.Waiting, reason, edits.UserId, now);
        db.SessionFileRemovals.Add(removal);
        if (atOnce)
        {
            file.Remove(edits.UserId, now);
        }
        else
        {
            edits.Tell(new SessionFileRemovalProposed(Guid.CreateVersion7(), now, on.Iep.Id, on.Iep.StudentId, session.Id, removal.Id, edits.UserId));
        }

        await files.LogAsync(
            found.Value!, atOnce ? IepHistoryKind.SessionFileRemoved : IepHistoryKind.SessionFileRemovalProposed, file.Kind, atOnce ? null : file.Kind, reason, ct);
        return await edits.SaveAsync(found.Value!, ct);
    }
}

internal sealed class AcceptSessionFileRemovalHandler(IepDbContext db, SessionFileWrites files, TimeProvider clock)
    : ICommandHandler<AcceptSessionFileRemovalCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(AcceptSessionFileRemovalCommand command, CancellationToken ct = default)
    {
        Result<(SessionToChange Found, SessionFileRemoval Removal)> waiting = await files.FindWaitingAsync(command.SessionId, command.RemovalId, ct);
        if (waiting.IsFailure)
        {
            return waiting.Error;
        }

        (SessionToChange found, SessionFileRemoval removal) = waiting.Value;
        SessionFile file = await db.SessionFiles.Where(SessionFile.IsThere).SingleAsync(f => f.Id == removal.FileId, ct);
        return await files.AcceptAsync(found, removal, file, clock.GetUtcNow(), ct);
    }
}

internal sealed class RejectSessionFileRemovalValidator : AbstractValidator<RejectSessionFileRemovalCommand>
{
    public RejectSessionFileRemovalValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class RejectSessionFileRemovalHandler(SessionEditWrites edits, SessionFileWrites files, TimeProvider clock)
    : ICommandHandler<RejectSessionFileRemovalCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(RejectSessionFileRemovalCommand command, CancellationToken ct = default)
    {
        Result<(SessionToChange Found, SessionFileRemoval Removal)> waiting = await files.FindWaitingAsync(command.SessionId, command.RemovalId, ct);
        if (waiting.IsFailure)
        {
            return waiting.Error;
        }

        (SessionToChange found, SessionFileRemoval removal) = waiting.Value;
        DateTimeOffset now = clock.GetUtcNow();
        string reason = command.Reason!.Trim();
        removal.Reject(reason, edits.UserId, now);
        files.TellDecided(found, removal, now);
        await files.LogAsync(found, IepHistoryKind.SessionFileRemovalRejected, removal.Kind, removal.Kind, reason, ct);
        return await edits.SaveAsync(found, ct);
    }
}

// ---- what a Supervisor asks for, and lets the guardians see

internal sealed class RequireSessionFileValidator : AbstractValidator<RequireSessionFileCommand>
{
    public RequireSessionFileValidator() => RuleFor(c => c.Kind).IsSessionFileKind().OverridePropertyName("fileKind");
}

internal sealed class RequireSessionFileHandler(IepDbContext db, SessionEditWrites edits, SessionFileWrites files, TimeProvider clock)
    : ICommandHandler<RequireSessionFileCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(RequireSessionFileCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToChangeAsync(command.SessionId, null, s => s.RequireFileRefusal, alsoEnded: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        SessionFileKind kind = Enum.Parse<SessionFileKind>(command.Kind!);
        db.RequiredFiles.Add(RequiredFile.Of(command.SessionId, kind, edits.UserId, clock.GetUtcNow()));
        await files.LogAsync(found.Value!, IepHistoryKind.SessionFileRequired, null, kind, null, ct);
        return await edits.SaveAsync(found.Value!, ct);
    }
}

internal sealed class StopRequiringSessionFileHandler(IepDbContext db, SessionEditWrites edits, SessionFileWrites files)
    : ICommandHandler<StopRequiringSessionFileCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(StopRequiringSessionFileCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToChangeAsync(command.SessionId, null, s => s.RequireFileRefusal, alsoEnded: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (await db.RequiredFiles.SingleOrDefaultAsync(f => f.Id == command.RequiredFileId && f.SessionId == command.SessionId, ct) is not { } required)
        {
            return IepErrors.RequiredFileNotFound;
        }

        db.RequiredFiles.Remove(required);
        await files.LogAsync(found.Value!, IepHistoryKind.SessionFileNoLongerRequired, required.Kind, null, null, ct);
        return await edits.SaveAsync(found.Value!, ct);
    }
}

internal sealed class SetSessionFileGuardianViewValidator : AbstractValidator<SetSessionFileGuardianViewCommand>
{
    public SetSessionFileGuardianViewValidator() => RuleFor(c => c.IsShown).NotNull();
}

/// <summary>An IEP that ended allows it too, as it allows hiding a session. The guardians are told of a file that they newly see, and not when it is hidden.</summary>
internal sealed class SetSessionFileGuardianViewHandler(IepDbContext db, SessionEditWrites edits, SessionFileNewsWrites news)
    : ICommandHandler<SetSessionFileGuardianViewCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(SetSessionFileGuardianViewCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToChangeAsync(command.SessionId, null, _ => null, alsoEnded: true, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Session session, IndividualPlan iep, bool isShown) = (found.Value!.Session, found.Value.On.Iep, command.IsShown!.Value);
        if (await db.SessionFiles.Where(SessionFile.IsThere).SingleOrDefaultAsync(f => f.Id == command.FileId && f.SessionId == session.Id, ct) is not { } file)
        {
            return IepErrors.SessionFileNotFound;
        }

        if (isShown && session.WasHeldInGroup)
        {
            return IepErrors.SessionFileOfGroup;
        }

        if (isShown != file.IsShownToGuardians)
        {
            file.ShowToGuardians(isShown);
            await edits.LogOfContentAsync(
                found.Value, IepHistoryKind.SessionFileGuardianViewChanged,
                [new IepChange("fileKind", null, IepValue.Of(file.Kind.ToString())), new IepChange("fileShown", ShownAs(!isShown), ShownAs(isShown))], ct);
            await news.OfSessionAsync(session, iep, edits.UserId, ct);
        }

        return await edits.SaveAsync(found.Value, ct);

        static IepValue? ShownAs(bool value) => IepValue.Of(value ? "true" : "false");
    }
}
