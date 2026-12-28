using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

internal sealed class OpenReportRequestValidator : AbstractValidator<OpenReportRequestCommand>
{
    public OpenReportRequestValidator()
    {
        RuleFor(c => c.StudentId).NotEmpty();
        RuleFor(c => c.Note).MaximumLength(Message.TextMaxLength);
    }
}

internal sealed class OpenReportRequestHandler(
    ConversationsDbContext db, ConversationAccess access, OpeningWrites opening, IStudentDirectory students, BranchClockReads branchClock, TimeProvider clock)
    : ICommandHandler<OpenReportRequestCommand, ConversationDetails>
{
    public async Task<Result<ConversationDetails>> HandleAsync(OpenReportRequestCommand command, CancellationToken ct = default)
    {
        if ((await students.GetAsync([command.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return ConversationsErrors.StudentNotFound;
        }

        // Only a guardian asks, as with a Question.
        Conversation request = opening.New(student.Id, ReportRequest.TitleOf(await branchClock.TodayAsync(student.BranchId, ct)));
        if (await access.CallerInAsync(request, ct) is not { Source: ParticipantSources.Guardians, CanWrite: true } guardian)
        {
            return ConversationsErrors.StudentNotFound;
        }

        if (string.IsNullOrWhiteSpace(command.Note))
        {
            db.Outbox().Enqueue(new ReportRequestOpened(Guid.CreateVersion7(), clock.GetUtcNow(), request.Id));
        }

        return await opening.OpenAsync(request, ConversationKind.ReportRequest, guardian, guardian, command.Note, [], ct);
    }
}

/// <summary>Tells of a request without a note as of a message of the guardian who opened it.</summary>
internal sealed class ReportRequestOpenedHandler(ConversationsDbContext db, ToldWrites told, AnsweredWrites answered) : IIntegrationEventHandler<ReportRequestOpened>
{
    public async Task HandleAsync(ReportRequestOpened e, CancellationToken ct)
    {
        Conversation request = await db.Conversations.AsNoTracking().Include(c => c.Participants).SingleAsync(c => c.Id == e.ConversationId, ct);
        await told.TellAsync(
            request, new Told(request.Participants.Single(p => p.Source == ParticipantSources.Guardians).Id, request.OpenedBy, request.OpenedAt, SubjectId: null), ct);

        // It can have been answered before anybody was told.
        if (await db.InboxEntries.AnyAsync(i => i.ConversationId == request.Id && i.AnsweredAt != null, ct))
        {
            await answered.MarkHandledAsync(request.Id, ct);
        }
    }
}
