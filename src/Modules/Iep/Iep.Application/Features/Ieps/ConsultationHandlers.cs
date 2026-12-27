using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal abstract class ConsultationValidator<T> : AbstractValidator<T>
    where T : IConsultationValues
{
    protected ConsultationValidator()
    {
        RuleFor(c => c.HeldOn).NotNull();
        RuleFor(c => c.Participants).NotEmpty().MaximumLength(IepConsultation.ParticipantsMaxLength);
        RuleFor(c => c.Topic).NotEmpty().MaximumLength(IepConsultation.TopicMaxLength);
        RuleFor(c => c.Outcome).MaximumLength(Written.NoteMaxLength);
        RuleFor(c => c.Notes).MaximumLength(Written.NoteMaxLength);
    }
}

internal sealed class ConsultationReads(IepServiceReads dates)
{
    public async Task<Result<ConsultationTerms>> TermsAsync(IepToChange edit, IConsultationValues values, CancellationToken ct) =>
        values.HeldOn > await dates.TodayAsync(edit.Rights.Student!, ct)
            ? IepErrors.ConsultationInFuture
            : new ConsultationTerms(
                values.HeldOn!.Value, values.Participants!.Trim(), values.Topic!.Trim(), Written.OrNull(values.Outcome), Written.OrNull(values.Notes));
}

internal sealed class AddConsultationValidator : ConsultationValidator<AddConsultationCommand>;

internal sealed class AddConsultationHandler(IepEditWrites edits, ConsultationReads consultations) : ICommandHandler<AddConsultationCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddConsultationCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindToAddConsultationAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (found.Value!.Iep.Status != IepStatus.Active)
        {
            return IepErrors.ConsultationOnActiveOnly;
        }

        Result<ConsultationTerms> terms = await consultations.TermsAsync(found.Value, command, ct);
        return terms.IsFailure
            ? terms.Error
            : await edits.SaveAsync(
                found.Value, IepHistoryKind.ConsultationAdded, (i, now) => i.AddConsultation(terms.Value!, edits.UserId, now), ct);
    }
}

internal sealed class CorrectConsultationValidator : ConsultationValidator<CorrectConsultationCommand>;

internal sealed class CorrectConsultationHandler(IepEditWrites edits, ConsultationReads consultations) : ICommandHandler<CorrectConsultationCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(CorrectConsultationCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (found.Value!.Iep.Consultations.SingleOrDefault(c => c.Id == command.ConsultationId) is not { } entry)
        {
            return IepErrors.ConsultationNotFound;
        }

        Result<ConsultationTerms> terms = await consultations.TermsAsync(found.Value, command, ct);
        return terms.IsFailure
            ? terms.Error
            : await edits.SaveAsync(
                found.Value, IepHistoryKind.ConsultationChanged, (i, now) => i.CorrectConsultation(entry, terms.Value!, edits.UserId, now), ct);
    }
}

internal sealed class RemoveConsultationHandler(IepEditWrites edits) : ICommandHandler<RemoveConsultationCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveConsultationCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error
            : found.Value!.Iep.Consultations.SingleOrDefault(c => c.Id == command.ConsultationId) is { } entry
                ? await edits.SaveAsync(found.Value, IepHistoryKind.ConsultationRemoved, (i, now) => i.RemoveConsultation(entry, now), ct)
                : IepErrors.ConsultationNotFound;
    }
}
