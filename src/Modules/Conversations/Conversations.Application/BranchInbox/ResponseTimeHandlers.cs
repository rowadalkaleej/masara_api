using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

internal sealed class GetResponseTimeHandler(ResponseTimeReads responseTime) : IQueryHandler<GetResponseTimeQuery, ResponseTime>
{
    public async Task<Result<ResponseTime>> HandleAsync(GetResponseTimeQuery query, CancellationToken ct = default) =>
        await responseTime.IsCallerASupervisorAsync(ct)
            ? await responseTime.GetAsync(ct)
            : ConversationsErrors.ResponseTimeNotAllowed;
}

internal sealed class SetResponseTimeValidator : AbstractValidator<SetResponseTimeCommand>
{
    public SetResponseTimeValidator() => RuleFor(c => c.WorkingDays).GreaterThan(0);
}

internal sealed class SetResponseTimeHandler(ConversationsDbContext db, ResponseTimeReads responseTime) : ICommandHandler<SetResponseTimeCommand, ResponseTime>
{
    public async Task<Result<ResponseTime>> HandleAsync(SetResponseTimeCommand command, CancellationToken ct = default)
    {
        if (!await responseTime.IsCallerASupervisorAsync(ct))
        {
            return ConversationsErrors.ResponseTimeNotAllowed;
        }

        ResponseTimeSetting? setting = await db.ResponseTime.SingleOrDefaultAsync(ct);
        if (setting is null)
        {
            setting = ResponseTimeSetting.Default();
            db.ResponseTime.Add(setting);
        }

        if (command.ExpectedVersion is { } expected && expected != setting.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        setting.Set(command.WorkingDays);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first changes at once.
            return ConcurrencyErrors.Conflict;
        }

        return ResponseTimeReads.Details(setting);
    }
}
