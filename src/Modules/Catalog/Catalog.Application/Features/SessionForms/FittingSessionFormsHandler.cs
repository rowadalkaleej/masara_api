using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Application.Features.AgeRanges;
using Catalog.Application.Features.MedicalLinks;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.SessionForms;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.SessionForms;

internal sealed class ListFittingSessionFormsHandler(ISessionFormDirectory forms) : IQueryHandler<ListFittingSessionFormsQuery, IReadOnlyList<SessionForm>>
{
    public async Task<Result<IReadOnlyList<SessionForm>>> HandleAsync(ListFittingSessionFormsQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<SessionForm>>(
            [.. (await forms.GetFittingAsync(query.DiagnosisIds, query.CategoryId, query.DisciplineIds, ct)).Select(f => f.Form)]);
}

internal sealed class SessionFormDirectory(CatalogDbContext db) : ISessionFormDirectory
{
    private const string DisciplineLink = DefinitionLinks.AttributePrefix + A.Discipline;

    public async Task<IReadOnlyList<FittingSessionForm>> GetFittingAsync(
        IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, IReadOnlyCollection<Guid> disciplineIds, CancellationToken ct = default)
    {
        // The forms of the offer, by the same rule, then those of the disciplines and the shared default form.
        Guid[] offered = [.. await MedicalLinkReader.LinkedToAsync(db, diagnosisIds, categoryId, ct)];
        Guid[] disciplines = [.. disciplineIds];
        List<ReferenceDefinition> forms = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.SessionForm && d.Status == DefinitionStatus.Active
                && (offered.Contains(d.Id) || db.StandardSetEntries.Any(e => e.DefinitionId == d.Id)
                    || db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == DisciplineLink && disciplines.Contains(l.TargetId))
                    || !db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == DisciplineLink)))
            .OrderBy(d => d.Code).ToListAsync(ct);
        return
        [
            .. (await ReadAsync(forms, ct)).OrderByDescending(f => f.IsSharedDefault)
                .Select(f => new FittingSessionForm(f, offered.Contains(f.Id) || f.Discipline is { } discipline && disciplines.Contains(discipline.Id))),
        ];
    }

    public async Task<IReadOnlyList<SessionForm>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        Guid[] wanted = [.. ids.Distinct()];
        return wanted.Length == 0 ? [] : await ReadAsync(
            await db.Definitions.AsNoTracking().Where(d => d.Type == CatalogDefinitions.SessionForm && wanted.Contains(d.Id)).OrderBy(d => d.Code).ToListAsync(ct), ct);
    }

    private async Task<IReadOnlyList<SessionForm>> ReadAsync(List<ReferenceDefinition> forms, CancellationToken ct)
    {
        Guid[] ids = [.. forms.Select(f => f.Id)];
        Dictionary<Guid, EntryName> linked = await db.Definitions.AsNoTracking()
            .Where(d => db.DefinitionLinks.Any(l => l.TargetId == d.Id && ids.Contains(l.SourceId)))
            .ToDictionaryAsync(d => d.Id, d => new EntryName(d.Id, d.Code, d.NameAr, d.NameEn), ct);
        ILookup<Guid, LinkedAgeRange> ageRanges = await AgeRangeReader.OfAsync(db, ids, ct);
        return [.. forms.Select(f => Read(f, linked, [.. ageRanges[f.Id]]))];
    }

    private static SessionForm Read(ReferenceDefinition form, Dictionary<Guid, EntryName> linked, IReadOnlyList<LinkedAgeRange> ageRanges)
    {
        JsonObject attributes = DefinitionAttributes.Parse(form.Attributes);
        EntryName? discipline = Linked(A.Discipline);
        return new SessionForm(
            form.Id, form.Code, form.NameAr, form.NameEn, discipline is null, discipline, Linked(A.Category), Linked(A.Diagnosis),
            List<SessionFormQuestion>(A.Questions), List<RequiredAttachment>(A.RequiredAttachments), form.ReviewedAt is not null, ageRanges);

        EntryName? Linked(string name) => attributes[name]?.GetValue<string>() is { } id ? linked[Guid.Parse(id)] : null;

        IReadOnlyList<T> List<T>(string name) => attributes[name].Deserialize<IReadOnlyList<T>>(JsonSerializerOptions.Web) ?? [];
    }
}
