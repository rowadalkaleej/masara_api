using BuildingBlocks.Messaging;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using FluentValidation;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

internal sealed class GetStudentToWriteAboutHandler(StartingAccess access) : IQueryHandler<GetStudentToWriteAboutQuery, ConversationStudent>
{
    public async Task<Result<ConversationStudent>> HandleAsync(GetStudentToWriteAboutQuery query, CancellationToken ct = default)
    {
        Result<StudentSummary> found = await access.StudentToWriteAboutAsync(query.StudentId, ct);
        return found.IsFailure ? found.Error : new ConversationStudent(found.Value!.Id, found.Value.FullNameAr, found.Value.FullNameEn);
    }
}

/// <summary>The rules of the first message are those of a guardian's question.</summary>
internal sealed class StartConversationValidator : AbstractValidator<StartConversationCommand>
{
    public StartConversationValidator()
    {
        RuleFor(c => c.StudentId).NotEmpty();
        RuleFor(c => c.Title).NotEmpty().MaximumLength(Conversation.TitleMaxLength);
        RuleFor(c => c.Message).NotEmpty().When(c => c.Files.Count == 0);
        RuleFor(c => c.Message).MaximumLength(Message.TextMaxLength);
        RuleFor(c => c.Files).WithinFileCount();
    }
}

internal sealed class StartConversationHandler(StartingAccess access, ConversationAccess conversations, OpeningWrites opening)
    : ICommandHandler<StartConversationCommand, ConversationDetails>
{
    public async Task<Result<ConversationDetails>> HandleAsync(StartConversationCommand command, CancellationToken ct = default)
    {
        Result<StudentSummary> found = await access.StudentToWriteAboutAsync(command.StudentId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Conversation question = opening.New(command.StudentId, command.Title);
        Participant supervisor = question.Participants.Single(p => p.Source == ParticipantSources.Supervisors);
        return await opening.OpenAsync(
            question, ConversationKind.Question, supervisor, await conversations.CallerInAsync(question, ct) ?? supervisor, command.Message, command.Files, ct);
    }
}
