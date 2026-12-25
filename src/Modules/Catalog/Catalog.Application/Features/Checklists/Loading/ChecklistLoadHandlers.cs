using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Storage;
using SharedKernel;

namespace Catalog.Application.Features.Checklists.Loading;

internal sealed class GetChecklistTemplateHandler : IQueryHandler<GetChecklistTemplateQuery, byte[]>
{
    public Task<Result<byte[]>> HandleAsync(GetChecklistTemplateQuery query, CancellationToken ct = default) =>
        Task.FromResult(Result.Success(ChecklistTemplate.Write([])));
}

/// <summary>Loads the file in a transaction that is never committed.</summary>
internal sealed class PreviewChecklistLoadHandler(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, ICurrentUser user, TimeProvider clock)
    : IQueryHandler<PreviewChecklistLoadQuery, ChecklistLoadPreview>
{
    public async Task<Result<ChecklistLoadPreview>> HandleAsync(PreviewChecklistLoadQuery query, CancellationToken ct = default)
    {
        await using IDbContextTransaction transaction = await AmbientTransactions.BeginOrJoinAsync(db, ct)
            ?? throw new InvalidOperationException("A preview is rolled back, so it is never a part of a command.");
        try
        {
            Result<ChecklistLoad> load = await new ChecklistLoader(db, engine, user, clock).LoadAsync(query.Id, query.Input, query.File, null, ct);
            return load.IsSuccess ? load.Value!.Preview : load.Error;
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None);
            AmbientTransactions.Release(db);
        }
    }
}

internal sealed class LoadChecklistHandler(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<LoadChecklistCommand, ChecklistDetails>
{
    public async Task<Result<ChecklistDetails>> HandleAsync(LoadChecklistCommand command, CancellationToken ct = default)
    {
        Result<ChecklistLoad> load = await new ChecklistLoader(db, engine, user, clock)
            .LoadAsync(command.Id, command.Input, command.File, command.ExpectedVersion, ct);
        if (load.IsFailure)
        {
            return load.Error;
        }

        return load.Value!.Checklist is { } checklist
            ? await ChecklistPages.ReadAsync(db, checklist, ct)
            : Error.BadRequest("catalog.checklists.file_has_errors", "The file has errors, so nothing was saved.").WithExtension("preview", load.Value.Preview);
    }
}
