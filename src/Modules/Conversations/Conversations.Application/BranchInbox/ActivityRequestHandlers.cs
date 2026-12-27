using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Iep.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

internal sealed class GetActivityOfferHandler(ActivityRequestAccess access, BranchClockReads branchClock) : IQueryHandler<GetActivityOfferQuery, ActivityOffer>
{
    public async Task<Result<ActivityOffer>> HandleAsync(GetActivityOfferQuery query, CancellationToken ct = default)
    {
        Result<(StudentSummary, StudentFamilyActivities)> found = await access.OfferedAsync(query.StudentId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (StudentSummary student, StudentFamilyActivities offered) = found.Value;
        return new ActivityOffer(
            offered.IepId, new ConversationStudent(student.Id, student.FullNameAr, student.FullNameEn), await branchClock.TodayAsync(student.BranchId, ct),
            [
                .. offered.Activities.Select(a => new OfferedActivity(
                    a.SourceId, a.IsSuggested, a.ObjectiveId, new ConversationText(a.Objective.Ar, a.Objective.En),
                    new ConversationText(a.Instruction.Ar, a.Instruction.En))),
            ]);
    }
}

internal sealed class NewActivityValidator : AbstractValidator<NewActivity>
{
    public NewActivityValidator()
    {
        RuleFor(a => a.SourceId).NotEmpty();
        RuleFor(a => a.Instruction).Must(t => t is null || !string.IsNullOrWhiteSpace(t.Ar) || !string.IsNullOrWhiteSpace(t.En))
            .WithErrorCode(ValidationErrorCodes.Required).WithMessage("An activity needs an instruction in one language at least.");
        RuleFor(a => a.Instruction!.Ar).MaximumLength(ActivityRequest.InstructionMaxLength).When(a => a.Instruction is not null);
        RuleFor(a => a.Instruction!.En).MaximumLength(ActivityRequest.InstructionMaxLength).When(a => a.Instruction is not null);
    }
}

internal sealed class OpenActivityRequestValidator : AbstractValidator<OpenActivityRequestCommand>
{
    public OpenActivityRequestValidator()
    {
        RuleFor(c => c.StudentId).NotEmpty();
        RuleFor(c => c.Title).NotEmpty().MaximumLength(Conversation.TitleMaxLength);
        RuleFor(c => c.Message).MaximumLength(Message.TextMaxLength);
        RuleFor(c => c.Activities).NotEmpty();
        RuleFor(c => c.Activities).Must(a => a.Count <= ActivityRequest.MaxActivities)
            .WithErrorCode("conversations.activity_requests.too_many").WithMessage($"A request has at most {ActivityRequest.MaxActivities} activities.");
        RuleFor(c => c.Activities).Must(a => a.Where(x => x is not null).Select(x => x.SourceId).Distinct().Count() == a.Count(x => x is not null))
            .WithErrorCode("conversations.activity_requests.chosen_twice").WithMessage("An activity is in a request once.");
        RuleForEach(c => c.Activities).NotNull().SetValidator(new NewActivityValidator());
    }
}

internal sealed class OpenActivityRequestHandler(
    ConversationsDbContext db, ActivityRequestAccess access, ConversationAccess conversations, OpeningWrites opening, BranchClockReads branchClock,
    TimeProvider clock)
    : ICommandHandler<OpenActivityRequestCommand, ConversationDetails>
{
    public async Task<Result<ConversationDetails>> HandleAsync(OpenActivityRequestCommand command, CancellationToken ct = default)
    {
        Result<(StudentSummary, StudentFamilyActivities)> found = await access.OfferedAsync(command.StudentId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (StudentSummary student, StudentFamilyActivities offered) = found.Value;
        DateOnly today = await branchClock.TodayAsync(student.BranchId, ct);
        FieldError[] passed =
        [
            .. command.Activities.Index().Where(a => a.Item.DueOn < today).Select(a => new FieldError(
                $"activities[{a.Index}].dueOn", "conversations.activity_requests.date_passed", "The date of an activity is not before today.")),
        ];
        if (passed.Length > 0)
        {
            return new ValidationError(passed);
        }

        var sources = offered.Activities.ToDictionary(a => a.SourceId);
        List<ActivityTerms> terms = [];
        foreach (NewActivity chosen in command.Activities)
        {
            if (!sources.TryGetValue(chosen.SourceId!.Value, out FamilyActivity? source))
            {
                return ConversationsErrors.ActivityNotOffered;
            }

            terms.Add(new ActivityTerms(
                source.ObjectiveId, new SentText(source.Objective.Ar, source.Objective.En),
                chosen.Instruction is { } own ? new SentText(OrNull(own.Ar), OrNull(own.En)) : new SentText(source.Instruction.Ar, source.Instruction.En),
                chosen.DueOn));
        }

        Conversation request = opening.New(student.Id, command.Title);
        Participant supervisor = request.Participants.Single(p => p.Source == ParticipantSources.Supervisors);
        db.ActivityRequests.Add(ActivityRequest.For(request, offered.IepId, terms));
        db.Outbox().Enqueue(new ActivityRequestOpened(Guid.CreateVersion7(), clock.GetUtcNow(), request.Id));
        return await opening.OpenAsync(
            request, ConversationKind.ActivityRequest, supervisor, await conversations.CallerInAsync(request, ct) ?? supervisor, command.Message, [], ct,
            tellsOfMessage: false);

        static string? OrNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}

internal sealed class ListActivitiesToDoHandler(ConversationsDbContext db, IStudentDirectory students, IFamilyActivities families, ICurrentUser currentUser)
    : IQueryHandler<ListActivitiesToDoQuery, IReadOnlyList<ActivitiesToDo>>
{
    public async Task<Result<IReadOnlyList<ActivitiesToDo>>> HandleAsync(ListActivitiesToDoQuery query, CancellationToken ct = default)
    {
        Guid[] children = [.. await students.GetChildrenAsync(currentUser.UserId ?? Guid.Empty, ct)];
        var open = await db.ActivityRequests.AsNoTracking()
            .Join(db.Conversations.Where(c => c.HiddenAt == null && children.Contains(c.StudentId)), r => r.ConversationId, c => c.Id, (r, c) => new { r, c })
            .Where(x => db.InboxEntries.Any(e => e.ConversationId == x.c.Id && e.Status != ConversationStatus.Closed))
            .OrderBy(x => x.c.OpenedAt).ThenBy(x => x.c.Id)
            .Select(x => new
            {
                x.c.Id,
                x.c.StudentId,
                x.c.Title,
                x.r.IepId,
                Count = x.r.Activities.Count(a => !a.Marks.Any(m => m.RemovedAt == null)),
            })
            .Where(x => x.Count > 0).ToListAsync(ct);
        IReadOnlySet<Guid> active = open.Count == 0 ? new HashSet<Guid>() : await families.WhichAreActiveAsync([.. open.Select(x => x.IepId).Distinct()], ct);
        return open.Where(x => active.Contains(x.IepId)).Select(x => new ActivitiesToDo(x.Id, x.StudentId, x.Title, x.Count)).ToArray();
    }
}
