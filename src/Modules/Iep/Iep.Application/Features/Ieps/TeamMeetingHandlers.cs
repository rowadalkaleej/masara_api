using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class RecordTeamMeetingValidator : AbstractValidator<RecordTeamMeetingCommand>
{
    public RecordTeamMeetingValidator()
    {
        RuleFor(c => c.HeldOn).NotNull();
        RuleFor(c => c.Attendees).NotEmpty().MaximumLength(IepTeamMeeting.AttendeesMaxLength);
    }
}

internal sealed class RecordTeamMeetingHandler(IepDbContext db, IepEditWrites edits, IepServiceReads dates, TimeProvider clock)
    : ICommandHandler<RecordTeamMeetingCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RecordTeamMeetingCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (DateOnly heldOn, string attendees) = (command.HeldOn!.Value, command.Attendees!.Trim());
        if (heldOn > await dates.TodayAsync(found.Value!.Rights.Student!, ct))
        {
            return IepErrors.MeetingInFuture;
        }

        DateTimeOffset now = clock.GetUtcNow();
        IepTeamMeeting? meeting = await db.TeamMeetings.SingleOrDefaultAsync(m => m.IepId == command.Id, ct);
        IReadOnlyList<ServiceValue> before = IepTeamMeeting.ValuesOf(meeting);
        if (meeting is null)
        {
            meeting = IepTeamMeeting.Of(command.Id, heldOn, attendees, edits.UserId, now);
            db.TeamMeetings.Add(meeting);
        }
        else
        {
            meeting.Correct(heldOn, attendees);
        }

        IReadOnlyList<IepChange> changes = ServiceValue.Changed(before, IepTeamMeeting.ValuesOf(meeting), of: null);
        return await edits.SaveAsync(found.Value, IepHistoryKind.TeamMeetingRecorded, (i, at) => i.Changed(changes, at), ct);
    }
}

internal sealed class AttachMeetingCopyValidator : AbstractValidator<AttachMeetingCopyCommand>
{
    public AttachMeetingCopyValidator() => RuleFor(c => c.Content).NotEmpty().OverridePropertyName("file");
}

internal sealed class AttachMeetingCopyHandler(IepDbContext db, IepEditWrites edits, IepFileWrites files) : ICommandHandler<AttachMeetingCopyCommand, IepItem>
{
    private static readonly IepFileKind Kind = new(
        "meeting", "signedCopy", IepHistoryKind.MeetingCopyAttached, AttachMeetingCopyCommand.MaxBytes, IepErrors.MeetingCopyTooLarge,
        IepErrors.MeetingCopyFileType);

    public async Task<Result<IepItem>> HandleAsync(AttachMeetingCopyCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error
            : !await db.TeamMeetings.AnyAsync(m => m.IepId == command.Id, ct) ? IepErrors.MeetingNotFound
            : await files.AttachAsync<MeetingCopy>(found.Value!, command.FileName, command.Content, Kind, ct);
    }
}

internal sealed class OpenMeetingCopyHandler(IepFileReads files) : ICommandHandler<OpenMeetingCopyCommand, MeetingCopyFile>
{
    public async Task<Result<MeetingCopyFile>> HandleAsync(OpenMeetingCopyCommand command, CancellationToken ct = default)
    {
        Result<(Stream Content, MeetingCopy File)> opened = await files.OpenAsync<MeetingCopy>(
            command.Id, command.MeetingCopyId, (by, now) => MeetingCopyOpening.Of(command.MeetingCopyId, by, now), IepErrors.MeetingCopyNotFound, ct);
        return opened.IsFailure ? opened.Error : new MeetingCopyFile(opened.Value.Content, opened.Value.File.ContentType, opened.Value.File.FileName);
    }
}

internal sealed class ListMeetingCopyOpeningsHandler(IepDbContext db, IepFileReads files, IepReads ieps)
    : IQueryHandler<ListMeetingCopyOpeningsQuery, IReadOnlyList<MeetingCopyOpeningItem>>
{
    public async Task<Result<IReadOnlyList<MeetingCopyOpeningItem>>> HandleAsync(ListMeetingCopyOpeningsQuery query, CancellationToken ct = default)
    {
        if (await files.RefusalOfLogAsync<MeetingCopy>(query.Id, query.MeetingCopyId, IepErrors.MeetingCopyNotFound, ct) is { } refusal)
        {
            return refusal;
        }

        List<MeetingCopyOpening> openings = await db.MeetingCopyOpenings.AsNoTracking().Where(o => o.MeetingCopyId == query.MeetingCopyId)
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(openings.Select(o => o.OpenedBy), ct);
        return openings.ConvertAll(o => new MeetingCopyOpeningItem(people[o.OpenedBy], o.OpenedAt));
    }
}
