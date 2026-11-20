using System.Reflection;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using SharedKernel;

namespace BuildingBlocks.Behaviors;

/// <summary>
/// For <see cref="IBranchScoped"/> messages: the caller must hold the message's
/// <see cref="RequiresPermissionAttribute"/> permission in the targeted branch, or the handler is never
/// called and the result is 404 (<see cref="ScopeErrors.NotFound"/>). <see cref="IRequiresActiveBranch"/> messages
/// for an inactive branch get 409 <see cref="ScopeErrors.BranchInactive"/>. Other messages pass straight through.
/// Runs after validation and immediately before the handler.
/// </summary>
internal static class ScopeDecorator
{
    internal sealed class CommandHandler<TCommand, TResponse>(
        ICommandHandler<TCommand, TResponse> innerHandler,
        IScopeContext scope)
        : ICommandHandler<TCommand, TResponse>
        where TCommand : ICommand<TResponse>
    {
        public async Task<Result<TResponse>> HandleAsync(TCommand command, CancellationToken ct = default) =>
            await CheckAsync(command, scope, ct) is { } error
                ? Result.Failure<TResponse>(error)
                : await innerHandler.HandleAsync(command, ct);
    }

    internal sealed class CommandHandler<TCommand>(
        ICommandHandler<TCommand> innerHandler,
        IScopeContext scope)
        : ICommandHandler<TCommand>
        where TCommand : ICommand
    {
        public async Task<Result> HandleAsync(TCommand command, CancellationToken ct = default) =>
            await CheckAsync(command, scope, ct) is { } error
                ? Result.Failure(error)
                : await innerHandler.HandleAsync(command, ct);
    }

    internal sealed class QueryHandler<TQuery, TResponse>(
        IQueryHandler<TQuery, TResponse> innerHandler,
        IScopeContext scope)
        : IQueryHandler<TQuery, TResponse>
        where TQuery : IQuery<TResponse>
    {
        public async Task<Result<TResponse>> HandleAsync(TQuery query, CancellationToken ct = default) =>
            await CheckAsync(query, scope, ct) is { } error
                ? Result.Failure<TResponse>(error)
                : await innerHandler.HandleAsync(query, ct);
    }

    /// <summary>Null when the message may run. Outside the branch is 404 first, so an inactive branch the
    /// caller cannot see stays invisible; an inactive branch they can see refuses operational work.</summary>
    private static async Task<Error?> CheckAsync<TMessage>(TMessage message, IScopeContext scope, CancellationToken ct)
    {
        if (message is not IBranchScoped scoped)
        {
            return null;
        }

        if (!await scope.CanAccessBranchAsync(scoped.BranchId, PermissionOf<TMessage>.Code, ct))
        {
            return ScopeErrors.NotFound;
        }

        return message is IRequiresActiveBranch && !await scope.IsBranchActiveAsync(scoped.BranchId, ct)
            ? ScopeErrors.BranchInactive
            : null;
    }

    private static class PermissionOf<TMessage>
    {
        // ScopeRegistrationCheck guarantees every IBranchScoped message has the attribute; the null case
        // only remains for non-scoped messages, which never reach the lookup.
        public static readonly string? Code = typeof(TMessage).GetCustomAttribute<RequiresPermissionAttribute>()?.Permission;
    }
}
