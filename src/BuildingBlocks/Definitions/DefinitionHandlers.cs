using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace BuildingBlocks.Definitions;

// Generic handler bases. A module declares one empty sealed subclass of each (see DefinitionHandlers in
// Catalog.Application / Education.Application) so the CQRS scan finds a concrete handler per closed message type
// in that module's assembly and decorates it with that module's pipeline.

public abstract class ListDefinitionsHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : IQueryHandler<ListDefinitionsQuery<TModule>, PageResponse<DefinitionListItem>>
    where TContext : DbContext
{
    public Task<Result<PageResponse<DefinitionListItem>>> HandleAsync(ListDefinitionsQuery<TModule> query, CancellationToken ct = default) =>
        engine.ListAsync(query.Type, query.Filter, ct);
}

public abstract class GetDefinitionHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : IQueryHandler<GetDefinitionQuery<TModule>, DefinitionDetails>
    where TContext : DbContext
{
    public Task<Result<DefinitionDetails>> HandleAsync(GetDefinitionQuery<TModule> query, CancellationToken ct = default) =>
        engine.GetAsync(query.Type, query.Id, ct);
}

public abstract class LookupDefinitionsHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : IQueryHandler<LookupDefinitionsQuery<TModule>, IReadOnlyList<DefinitionSummary>>
    where TContext : DbContext
{
    public Task<Result<IReadOnlyList<DefinitionSummary>>> HandleAsync(LookupDefinitionsQuery<TModule> query, CancellationToken ct = default) =>
        engine.LookupAsync(new(query.Type, query.Search, query.ParentId, query.AncestorId, query.IncludeInactive, query.Ids, query.Limit), ct);
}

/// <summary>Bounds the ids for every module, wherever it stores its definitions.</summary>
public abstract class NameDefinitionsHandler<TModule> : IQueryHandler<NameDefinitionsQuery<TModule>, IReadOnlyList<DefinitionSummary>>
{
    public async Task<Result<IReadOnlyList<DefinitionSummary>>> HandleAsync(NameDefinitionsQuery<TModule> query, CancellationToken ct = default)
    {
        Guid[] ids = [.. query.Ids.Distinct()];
        return ids.Length > NamesByIds.Max
            ? new ValidationError([new FieldError("ids", NamesByIds.TooManyCode, NamesByIds.TooManyMessage)])
            : Result.Success(ids.Length == 0 ? [] : await FindAsync(ids, ct));
    }

    /// <summary>In one query.</summary>
    protected abstract Task<IReadOnlyList<DefinitionSummary>> FindAsync(Guid[] ids, CancellationToken ct);
}

public abstract class NameDefinitionsHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine) : NameDefinitionsHandler<TModule>
    where TContext : DbContext
{
    protected override Task<IReadOnlyList<DefinitionSummary>> FindAsync(Guid[] ids, CancellationToken ct) => engine.NameAsync(ids, ct);
}

public abstract class DefinitionUsageHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : IQueryHandler<DefinitionUsageQuery<TModule>, IReadOnlyList<UsageCount>>
    where TContext : DbContext
{
    public Task<Result<IReadOnlyList<UsageCount>>> HandleAsync(DefinitionUsageQuery<TModule> query, CancellationToken ct = default) =>
        engine.UsageAsync(query.Type, query.Id, ct);
}

public abstract class ListDefinitionRevisionsHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : IQueryHandler<ListDefinitionRevisionsQuery<TModule>, IReadOnlyList<DefinitionRevisionItem>>
    where TContext : DbContext
{
    public Task<Result<IReadOnlyList<DefinitionRevisionItem>>> HandleAsync(ListDefinitionRevisionsQuery<TModule> query, CancellationToken ct = default) =>
        engine.RevisionsAsync(query.Type, query.Id, null, ct);
}

public abstract class GetDefinitionRevisionHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : IQueryHandler<GetDefinitionRevisionQuery<TModule>, DefinitionRevisionItem>
    where TContext : DbContext
{
    public async Task<Result<DefinitionRevisionItem>> HandleAsync(GetDefinitionRevisionQuery<TModule> query, CancellationToken ct = default) =>
        await engine.RevisionsAsync(query.Type, query.Id, query.Revision, ct) is { IsSuccess: true } result
            ? result.Value![0]
            : (await engine.RevisionsAsync(query.Type, query.Id, query.Revision, ct)).Error;
}

public abstract class CreateDefinitionHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : ICommandHandler<CreateDefinitionCommand<TModule>, DefinitionDetails>
    where TContext : DbContext
{
    public Task<Result<DefinitionDetails>> HandleAsync(CreateDefinitionCommand<TModule> command, CancellationToken ct = default) =>
        engine.CreateAsync(command.Type, command.Input, ct);
}

public abstract class UpdateDefinitionHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : ICommandHandler<UpdateDefinitionCommand<TModule>, DefinitionDetails>
    where TContext : DbContext
{
    public Task<Result<DefinitionDetails>> HandleAsync(UpdateDefinitionCommand<TModule> command, CancellationToken ct = default) =>
        engine.UpdateAsync(command.Type, command.Id, command.Input, command.ExpectedVersion, ct);
}

public abstract class SetDefinitionStatusHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : ICommandHandler<SetDefinitionStatusCommand<TModule>, DefinitionDetails>
    where TContext : DbContext
{
    public Task<Result<DefinitionDetails>> HandleAsync(SetDefinitionStatusCommand<TModule> command, CancellationToken ct = default) =>
        engine.SetStatusAsync(command.Type, command.Id, command.Active, ct);
}

public abstract class ReviewDefinitionHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : ICommandHandler<ReviewDefinitionCommand<TModule>, DefinitionDetails>
    where TContext : DbContext
{
    public Task<Result<DefinitionDetails>> HandleAsync(ReviewDefinitionCommand<TModule> command, CancellationToken ct = default) =>
        engine.ReviewAsync(command.Type, command.Id, ct);
}

public abstract class DeleteDefinitionHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : ICommandHandler<DeleteDefinitionCommand<TModule>>
    where TContext : DbContext
{
    public Task<Result> HandleAsync(DeleteDefinitionCommand<TModule> command, CancellationToken ct = default) =>
        engine.DeleteAsync(command.Type, command.Id, ct);
}

public abstract class ReorderDefinitionsHandler<TModule, TContext>(DefinitionEngine<TModule, TContext> engine)
    : ICommandHandler<ReorderDefinitionsCommand<TModule>>
    where TContext : DbContext
{
    public Task<Result> HandleAsync(ReorderDefinitionsCommand<TModule> command, CancellationToken ct = default) =>
        engine.ReorderAsync(command.Type, command.ParentId, command.OrderedIds, ct);
}
