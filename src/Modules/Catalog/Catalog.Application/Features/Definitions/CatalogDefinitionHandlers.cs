using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Infrastructure.Persistence;

namespace Catalog.Application.Features.Definitions;

// One concrete handler per engine message, so this module's pipeline (and only this module's) wraps them.
internal sealed class ListCatalogDefinitions(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : ListDefinitionsHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class GetCatalogDefinition(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : GetDefinitionHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class LookupCatalogDefinitions(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : LookupDefinitionsHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class NameCatalogDefinitions(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : NameDefinitionsHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class CatalogDefinitionUsage(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : DefinitionUsageHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class ListCatalogDefinitionRevisions(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : ListDefinitionRevisionsHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class GetCatalogDefinitionRevision(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : GetDefinitionRevisionHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class CreateCatalogDefinition(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : CreateDefinitionHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class UpdateCatalogDefinition(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : UpdateDefinitionHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class SetCatalogDefinitionStatus(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : SetDefinitionStatusHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class ReviewCatalogDefinition(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : ReviewDefinitionHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class DeleteCatalogDefinition(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : DeleteDefinitionHandler<CatalogDefinitions, CatalogDbContext>(e);

internal sealed class ReorderCatalogDefinitions(DefinitionEngine<CatalogDefinitions, CatalogDbContext> e) : ReorderDefinitionsHandler<CatalogDefinitions, CatalogDbContext>(e);
