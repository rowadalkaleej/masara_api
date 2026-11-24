using BuildingBlocks.Definitions;
using Education.Contracts;
using Education.Infrastructure.Persistence;

namespace Education.Application.Features.Definitions;

// One concrete handler per engine message, so this module's pipeline (and only this module's) wraps them.
internal sealed class ListEducationDefinitions(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : ListDefinitionsHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class GetEducationDefinition(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : GetDefinitionHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class LookupEducationDefinitions(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : LookupDefinitionsHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class EducationDefinitionUsage(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : DefinitionUsageHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class ListEducationDefinitionRevisions(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : ListDefinitionRevisionsHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class GetEducationDefinitionRevision(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : GetDefinitionRevisionHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class CreateEducationDefinition(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : CreateDefinitionHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class UpdateEducationDefinition(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : UpdateDefinitionHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class SetEducationDefinitionStatus(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : SetDefinitionStatusHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class ReviewEducationDefinition(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : ReviewDefinitionHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class DeleteEducationDefinition(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : DeleteDefinitionHandler<EducationDefinitions, EducationDbContext>(e);

internal sealed class ReorderEducationDefinitions(DefinitionEngine<EducationDefinitions, EducationDbContext> e) : ReorderDefinitionsHandler<EducationDefinitions, EducationDbContext>(e);
