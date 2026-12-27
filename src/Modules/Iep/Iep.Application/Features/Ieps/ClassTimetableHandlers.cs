using BuildingBlocks;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class AttachClassTimetableValidator : AbstractValidator<AttachClassTimetableCommand>
{
    public AttachClassTimetableValidator() => RuleFor(c => c.Content).NotEmpty().OverridePropertyName("file");
}

/// <summary>The type is read from the content, never from the file name. The file there is stays as history.</summary>
internal sealed class AttachClassTimetableHandler(IepDbContext db, IepEditWrites edits, IFileStorage files, TimeProvider clock)
    : ICommandHandler<AttachClassTimetableCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AttachClassTimetableCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Result<string> type = Uploads.DocumentTypeOf(
            command.Content, AttachClassTimetableCommand.MaxBytes, IepErrors.ClassTimetableTooLarge, IepErrors.ClassTimetableFileType);
        if (type.IsFailure)
        {
            return type.Error;
        }

        // Saved first, because an IEP has one current file at a time.
        DateTimeOffset now = clock.GetUtcNow();
        ClassTimetable? current = await db.ClassTimetables.SingleOrDefaultAsync(t => t.IepId == command.Id && t.ReplacedAt == null, ct);
        current?.Replace(now);
        await db.SaveChangesAsync(ct);

        string name = Uploads.NameOf(command.FileName, "timetable", ClassTimetable.FileNameMaxLength);
        IReadOnlyList<IepChange> changes = [new IepChange("classTimetable", IepValue.Of(current?.FileName), IepValue.Of(name))];
        return await files.SaveWithAsync(command.Content, type.Value!, key =>
        {
            db.ClassTimetables.Add(ClassTimetable.Attach(command.Id, name, type.Value!, command.Content.LongLength, key, edits.UserId, now));
            return edits.SaveAsync(found.Value!, IepHistoryKind.ClassTimetableAttached, found.Value!.Iep.Changed(changes, now), now, ct);
        }, ct);
    }
}

/// <summary>Serves the file and logs who opened it, the log first. Every reader of the IEP opens the one it has now; for anyone but the
/// Supervisors there is no earlier one.</summary>
internal sealed class OpenClassTimetableHandler(IepDbContext db, IepAccess access, IFileStorage files, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<OpenClassTimetableCommand, ClassTimetableFile>
{
    public async Task<Result<ClassTimetableFile>> HandleAsync(OpenClassTimetableCommand command, CancellationToken ct = default)
    {
        IepRight right = (await access.ToIepAsync(command.Id, ct)).Right;
        if (right == IepRight.None)
        {
            return IepErrors.IepNotFound;
        }

        bool supervises = right == IepRight.Change;
        ClassTimetable? timetable = await db.ClassTimetables.AsNoTracking().SingleOrDefaultAsync(
            t => t.Id == command.ClassTimetableId && t.IepId == command.Id && (supervises || t.ReplacedAt == null), ct);
        return timetable is not null
            && await db.OpenLoggedAsync(
                files, ClassTimetableOpening.Of(timetable.Id, user.UserId ?? Guid.Empty, clock.GetUtcNow()), timetable.StorageKey, ct) is { } content
                ? new ClassTimetableFile(content, timetable.ContentType, timetable.FileName)
                : IepErrors.ClassTimetableNotFound;
    }
}

/// <summary>For any reader but the Supervisors, also who may open the file, there is no such log.</summary>
internal sealed class ListClassTimetableOpeningsHandler(IepDbContext db, IepAccess access, IepReads ieps)
    : IQueryHandler<ListClassTimetableOpeningsQuery, IReadOnlyList<ClassTimetableOpeningItem>>
{
    public async Task<Result<IReadOnlyList<ClassTimetableOpeningItem>>> HandleAsync(ListClassTimetableOpeningsQuery query, CancellationToken ct = default)
    {
        IepRight right = (await access.ToIepAsync(query.Id, ct)).Right;
        if (right != IepRight.Change)
        {
            return right == IepRight.None ? IepErrors.IepNotFound : IepErrors.ClassTimetableNotFound;
        }

        if (!await db.ClassTimetables.AnyAsync(t => t.Id == query.ClassTimetableId && t.IepId == query.Id, ct))
        {
            return IepErrors.ClassTimetableNotFound;
        }

        List<ClassTimetableOpening> openings = await db.ClassTimetableOpenings.AsNoTracking().Where(o => o.ClassTimetableId == query.ClassTimetableId)
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(openings.Select(o => o.OpenedBy), ct);
        return openings.ConvertAll(o => new ClassTimetableOpeningItem(people[o.OpenedBy], o.OpenedAt));
    }
}
