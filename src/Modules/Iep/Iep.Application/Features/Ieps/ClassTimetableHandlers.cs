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

internal sealed class AttachClassTimetableHandler(IepEditWrites edits, IepFileWrites files) : ICommandHandler<AttachClassTimetableCommand, IepItem>
{
    private static readonly IepFileKind Kind = new(
        "timetable", "classTimetable", IepHistoryKind.ClassTimetableAttached, AttachClassTimetableCommand.MaxBytes, IepErrors.ClassTimetableTooLarge,
        IepErrors.ClassTimetableFileType);

    public async Task<Result<IepItem>> HandleAsync(AttachClassTimetableCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error : await files.AttachAsync<ClassTimetable>(found.Value!, command.FileName, command.Content, Kind, ct);
    }
}

internal sealed class OpenClassTimetableHandler(IepFileReads files) : ICommandHandler<OpenClassTimetableCommand, ClassTimetableFile>
{
    public async Task<Result<ClassTimetableFile>> HandleAsync(OpenClassTimetableCommand command, CancellationToken ct = default)
    {
        Result<(Stream Content, ClassTimetable File)> opened = await files.OpenAsync<ClassTimetable>(
            command.Id, command.ClassTimetableId, (by, now) => ClassTimetableOpening.Of(command.ClassTimetableId, by, now), IepErrors.ClassTimetableNotFound, ct);
        return opened.IsFailure ? opened.Error : new ClassTimetableFile(opened.Value.Content, opened.Value.File.ContentType, opened.Value.File.FileName);
    }
}

internal sealed class ListClassTimetableOpeningsHandler(IepDbContext db, IepFileReads files, IepReads ieps)
    : IQueryHandler<ListClassTimetableOpeningsQuery, IReadOnlyList<ClassTimetableOpeningItem>>
{
    public async Task<Result<IReadOnlyList<ClassTimetableOpeningItem>>> HandleAsync(ListClassTimetableOpeningsQuery query, CancellationToken ct = default)
    {
        if (await files.RefusalOfLogAsync<ClassTimetable>(query.Id, query.ClassTimetableId, IepErrors.ClassTimetableNotFound, ct) is { } refusal)
        {
            return refusal;
        }

        List<ClassTimetableOpening> openings = await db.ClassTimetableOpenings.AsNoTracking().Where(o => o.ClassTimetableId == query.ClassTimetableId)
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(openings.Select(o => o.OpenedBy), ct);
        return openings.ConvertAll(o => new ClassTimetableOpeningItem(people[o.OpenedBy], o.OpenedAt));
    }
}
