using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Education.Contracts;
using Education.Infrastructure.Persistence;
using Education.Infrastructure.Structure;
using SharedKernel;

namespace Education.Application.Features.Definitions;

// One concrete handler per definition message of this module, over the typed tables (StructureService). The
// routes are the shared definition routes (MapDefinitionEndpoints), so requests and responses keep their shape.
internal sealed class ListEducationDefinitions(StructureService s) : IQueryHandler<ListDefinitionsQuery<EducationDefinitions>, PageResponse<DefinitionListItem>>
{
    public Task<Result<PageResponse<DefinitionListItem>>> HandleAsync(ListDefinitionsQuery<EducationDefinitions> query, CancellationToken ct = default) =>
        s.ListAsync(query.Type, query.Filter, ct);
}

internal sealed class GetEducationDefinition(StructureService s) : IQueryHandler<GetDefinitionQuery<EducationDefinitions>, DefinitionDetails>
{
    public Task<Result<DefinitionDetails>> HandleAsync(GetDefinitionQuery<EducationDefinitions> query, CancellationToken ct = default) =>
        s.GetAsync(query.Type, query.Id, ct);
}

internal sealed class LookupEducationDefinitions(StructureService s) : IQueryHandler<LookupDefinitionsQuery<EducationDefinitions>, IReadOnlyList<DefinitionSummary>>
{
    public Task<Result<IReadOnlyList<DefinitionSummary>>> HandleAsync(LookupDefinitionsQuery<EducationDefinitions> query, CancellationToken ct = default) =>
        s.LookupAsync(query.Type, query.Search, query.ParentId, query.AncestorId, query.IncludeInactive, query.Ids, query.Limit, ct);
}

internal sealed class NameEducationDefinitions(EducationDbContext db) : NameDefinitionsHandler<EducationDefinitions>
{
    protected override Task<IReadOnlyList<DefinitionSummary>> FindAsync(Guid[] ids, CancellationToken ct) => StructureReads.SummariesAsync(db, ids, ct);
}

internal sealed class EducationDefinitionUsage(StructureService s) : IQueryHandler<DefinitionUsageQuery<EducationDefinitions>, IReadOnlyList<UsageCount>>
{
    public Task<Result<IReadOnlyList<UsageCount>>> HandleAsync(DefinitionUsageQuery<EducationDefinitions> query, CancellationToken ct = default) =>
        s.UsageAsync(query.Type, query.Id, ct);
}

internal sealed class CreateEducationDefinition(StructureService s) : ICommandHandler<CreateDefinitionCommand<EducationDefinitions>, DefinitionDetails>
{
    public Task<Result<DefinitionDetails>> HandleAsync(CreateDefinitionCommand<EducationDefinitions> command, CancellationToken ct = default) =>
        s.CreateAsync(command.Type, command.Input, ct);
}

internal sealed class UpdateEducationDefinition(StructureService s) : ICommandHandler<UpdateDefinitionCommand<EducationDefinitions>, DefinitionDetails>
{
    public Task<Result<DefinitionDetails>> HandleAsync(UpdateDefinitionCommand<EducationDefinitions> command, CancellationToken ct = default) =>
        s.UpdateAsync(command.Type, command.Id, command.Input, command.ExpectedVersion, ct);
}

internal sealed class SetEducationDefinitionStatus(StructureService s) : ICommandHandler<SetDefinitionStatusCommand<EducationDefinitions>, DefinitionDetails>
{
    public Task<Result<DefinitionDetails>> HandleAsync(SetDefinitionStatusCommand<EducationDefinitions> command, CancellationToken ct = default) =>
        s.SetStatusAsync(command.Type, command.Id, command.Active, ct);
}

internal sealed class DeleteEducationDefinition(StructureService s) : ICommandHandler<DeleteDefinitionCommand<EducationDefinitions>>
{
    public Task<Result> HandleAsync(DeleteDefinitionCommand<EducationDefinitions> command, CancellationToken ct = default) =>
        s.DeleteAsync(command.Type, command.Id, ct);
}

internal sealed class ReorderEducationDefinitions(StructureService s) : ICommandHandler<ReorderDefinitionsCommand<EducationDefinitions>>
{
    public Task<Result> HandleAsync(ReorderDefinitionsCommand<EducationDefinitions> command, CancellationToken ct = default) =>
        s.ReorderAsync(command.Type, command.ParentId, command.OrderedIds, ct);
}
