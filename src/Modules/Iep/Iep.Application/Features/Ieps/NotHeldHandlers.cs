using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class MarkSessionNotHeldValidator : AbstractValidator<MarkSessionNotHeldCommand>
{
    /// <summary>What a person can say. That the IEP ended is for the system.</summary>
    private static readonly string[] Reasons = [.. Enum.GetNames<NotHeldReason>().Except([nameof(NotHeldReason.IepEnded)])];

    public MarkSessionNotHeldValidator()
    {
        RuleFor(c => c.Reason).NotEmpty();
        RuleFor(c => c.Reason).Must(r => Reasons.Contains(r)).WithErrorCode(ValidationErrorCodes.Invalid).When(c => !string.IsNullOrEmpty(c.Reason));
        RuleFor(c => c.Text).NotEmpty().MaximumLength(Written.NoteMaxLength).When(c => c.Reason == nameof(NotHeldReason.Other));
        RuleFor(c => c.Text).Must(t => Written.OrNull(t) is null).WithErrorCode(ValidationErrorCodes.Invalid)
            .WithMessage("Only the reason Other takes a text.").When(c => c.Reason != nameof(NotHeldReason.Other));
    }
}

internal sealed class MarkSessionNotHeldHandler(SessionEditWrites edits, TimeProvider clock) : ICommandHandler<MarkSessionNotHeldCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(MarkSessionNotHeldCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, command.ExpectedVersion, s => s.NotHeldRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        string? text = Written.OrNull(command.Text);
        found.Value!.Session.MarkNotHeld(Enum.Parse<NotHeldReason>(command.Reason!), text, edits.UserId, clock.GetUtcNow());

        // Setting it back takes both off the session, so the history keeps them.
        List<IepChange> why = [new IepChange("notHeldReason", null, IepValue.Of(command.Reason))];
        if (text is not null)
        {
            why.Add(new IepChange("reason", null, IepValue.Of(text)));
        }

        await edits.LogStatusAsync(found.Value, IepHistoryKind.SessionNotHeld, SessionStatus.Planned, ct, why);
        return await edits.SaveAsync(found.Value, ct);
    }
}

/// <summary>It does not bring the service to its total, as little as undoing a start.</summary>
internal sealed class SetSessionBackHandler(SessionEditWrites edits, BranchDateReads dates) : ICommandHandler<SetSessionBackCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(SetSessionBackCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, command.ExpectedVersion, s => s.SetBackRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        found.Value!.Session.SetBack(found.Value.On.Service, await dates.TodayAsync(found.Value.Rights.Student!, ct));
        await edits.LogStatusAsync(found.Value, IepHistoryKind.SessionSetBack, SessionStatus.NotHeld, ct);
        return await edits.SaveAsync(found.Value, ct);
    }
}
