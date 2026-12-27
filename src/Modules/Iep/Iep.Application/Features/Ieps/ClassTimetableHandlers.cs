using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class AttachClassTimetableValidator : AbstractValidator<AttachClassTimetableCommand>
{
    public AttachClassTimetableValidator() => RuleFor(c => c.Content).NotEmpty().OverridePropertyName("file");
}

internal sealed class AttachClassTimetableHandler(IepEditWrites edits, IepFileWrites files) : ICommandHandler<AttachClassTimetableCommand, IepItem>
{
    private static readonly IepFileKind Kind = new(
        "timetable", "classTimetable", IepHistoryKind.ClassTimetableAttached, IepErrors.ClassTimetableTooLarge,
        IepErrors.ClassTimetableFileType);

    public async Task<Result<IepItem>> HandleAsync(AttachClassTimetableCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error : await files.AttachAsync<ClassTimetable>(found.Value!, command.FileName, command.Content, Kind, ct);
    }
}

internal sealed class OpenClassTimetableHandler(IepFileReads files) : ICommandHandler<OpenClassTimetableCommand, IepFileContent>
{
    public Task<Result<IepFileContent>> HandleAsync(OpenClassTimetableCommand command, CancellationToken ct = default) =>
        files.OpenAsync<ClassTimetable, ClassTimetableOpening>(command.Id, command.ClassTimetableId, IepErrors.ClassTimetableNotFound, ct);
}

internal sealed class ListClassTimetableOpeningsHandler(IepFileReads files) : IQueryHandler<ListClassTimetableOpeningsQuery, IReadOnlyList<IepFileOpeningItem>>
{
    public Task<Result<IReadOnlyList<IepFileOpeningItem>>> HandleAsync(ListClassTimetableOpeningsQuery query, CancellationToken ct = default) =>
        files.OpeningsAsync<ClassTimetable, ClassTimetableOpening>(query.Id, query.ClassTimetableId, IepErrors.ClassTimetableNotFound, ct);
}
