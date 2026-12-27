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

internal sealed class RecordTeamMeetingHandler(IepDbContext db, IepEditWrites edits, BranchDateReads dates, TimeProvider clock)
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
        "meeting", "signedCopy", IepHistoryKind.MeetingCopyAttached, IepErrors.MeetingCopyTooLarge, IepErrors.MeetingCopyFileType);

    public async Task<Result<IepItem>> HandleAsync(AttachMeetingCopyCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error
            : !await db.TeamMeetings.AnyAsync(m => m.IepId == command.Id, ct) ? IepErrors.MeetingNotFound
            : await files.AttachAsync<MeetingCopy>(found.Value!, command.FileName, command.Content, Kind, ct);
    }
}

internal sealed class OpenMeetingCopyHandler(IepFileReads files) : ICommandHandler<OpenMeetingCopyCommand, IepFileContent>
{
    public Task<Result<IepFileContent>> HandleAsync(OpenMeetingCopyCommand command, CancellationToken ct = default) =>
        files.OpenAsync<MeetingCopy, MeetingCopyOpening>(command.Id, command.MeetingCopyId, IepErrors.MeetingCopyNotFound, ct);
}

internal sealed class ListMeetingCopyOpeningsHandler(IepFileReads files) : IQueryHandler<ListMeetingCopyOpeningsQuery, IReadOnlyList<IepFileOpeningItem>>
{
    public Task<Result<IReadOnlyList<IepFileOpeningItem>>> HandleAsync(ListMeetingCopyOpeningsQuery query, CancellationToken ct = default) =>
        files.OpeningsAsync<MeetingCopy, MeetingCopyOpening>(query.Id, query.MeetingCopyId, IepErrors.MeetingCopyNotFound, ct);
}
