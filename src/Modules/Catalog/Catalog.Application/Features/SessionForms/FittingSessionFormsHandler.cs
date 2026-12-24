using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.SessionForms;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.SessionForms;

internal sealed class ListFittingSessionFormsHandler(CatalogDbContext db) : IQueryHandler<ListFittingSessionFormsQuery, IReadOnlyList<SessionForm>>
{
    private const string DisciplineLink = DefinitionLinks.AttributePrefix + "discipline";

    public async Task<Result<IReadOnlyList<SessionForm>>> HandleAsync(ListFittingSessionFormsQuery query, CancellationToken ct = default)
    {
        // A form's only links are its discipline and its category or diagnosis.
        Guid[] asked = [.. query.DiagnosisIds, .. query.DisciplineIds, .. query.CategoryId is { } category ? [category] : Array.Empty<Guid>()];
        List<ReferenceDefinition> forms = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.SessionForm && d.Status == DefinitionStatus.Active
                && (db.DefinitionLinks.Any(l => l.SourceId == d.Id && asked.Contains(l.TargetId))
                    || !db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == DisciplineLink)))
            .OrderBy(d => d.Code).ToListAsync(ct);

        Guid[] ids = [.. forms.Select(f => f.Id)];
        Dictionary<Guid, EntryName> linked = await db.Definitions.AsNoTracking()
            .Where(d => db.DefinitionLinks.Any(l => l.TargetId == d.Id && ids.Contains(l.SourceId)))
            .ToDictionaryAsync(d => d.Id, d => new EntryName(d.Id, d.Code, d.NameAr, d.NameEn), ct);
        return Result.Success<IReadOnlyList<SessionForm>>([.. forms.Select(f => Read(f, linked)).OrderByDescending(f => f.IsSharedDefault)]);
    }

    private static SessionForm Read(ReferenceDefinition form, Dictionary<Guid, EntryName> linked)
    {
        JsonObject attributes = DefinitionAttributes.Parse(form.Attributes);
        EntryName? discipline = Linked("discipline");
        return new SessionForm(
            form.Id, form.Code, form.NameAr, form.NameEn, discipline is null, discipline, Linked("category"), Linked("diagnosis"),
            List<SessionFormQuestion>("questions"), List<RequiredAttachment>("requiredAttachments"), form.ReviewedAt is not null);

        EntryName? Linked(string name) => attributes[name]?.GetValue<string>() is { } id ? linked[Guid.Parse(id)] : null;

        IReadOnlyList<T> List<T>(string name) => attributes[name].Deserialize<IReadOnlyList<T>>(JsonSerializerOptions.Web) ?? [];
    }
}
