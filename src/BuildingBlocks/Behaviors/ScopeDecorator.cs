using System.Reflection;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using SharedKernel;

namespace BuildingBlocks.Behaviors;

/// <summary>
/// For <see cref="IBranchScoped"/> messages: the caller must hold the message's
/// <see cref="RequiresPermissionAttribute"/> permission in the targeted branch, or the handler is never
/// called and the result is 404 (<see cref="ScopeErrors.NotFound"/>). Other messages pass straight through.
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
            await IsAllowedAsync(command, scope, ct)
                ? await innerHandler.HandleAsync(command, ct)
                : Result.Failure<TResponse>(ScopeErrors.NotFound);
    }

    internal sealed class CommandHandler<TCommand>(
        ICommandHandler<TCommand> innerHandler,
        IScopeContext scope)
        : ICommandHandler<TCommand>
        where TCommand : ICommand
    {
        public async Task<Result> HandleAsync(TCommand command, CancellationToken ct = default) =>
            await IsAllowedAsync(command, scope, ct)
                ? await innerHandler.HandleAsync(command, ct)
                : Result.Failure(ScopeErrors.NotFound);
    }

    internal sealed class QueryHandler<TQuery, TResponse>(
        IQueryHandler<TQuery, TResponse> innerHandler,
        IScopeContext scope)
        : IQueryHandler<TQuery, TResponse>
        where TQuery : IQuery<TResponse>
    {
        public async Task<Result<TResponse>> HandleAsync(TQuery query, CancellationToken ct = default) =>
            await IsAllowedAsync(query, scope, ct)
                ? await innerHandler.HandleAsync(query, ct)
                : Result.Failure<TResponse>(ScopeErrors.NotFound);
    }

    private static async Task<bool> IsAllowedAsync<TMessage>(TMessage message, IScopeContext scope, CancellationToken ct) =>
        message is not IBranchScoped scoped
        || await scope.CanAccessBranchAsync(scoped.BranchId, PermissionOf<TMessage>.Code, ct);

    private static class PermissionOf<TMessage>
    {
        // ScopeRegistrationCheck guarantees every IBranchScoped message has the attribute; the null case
        // only remains for non-scoped messages, which never reach the lookup.
        public static readonly string? Code = typeof(TMessage).GetCustomAttribute<RequiresPermissionAttribute>()?.Permission;
    }
}
