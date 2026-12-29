using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Application.Features.AgeRanges;
using Catalog.Application.Features.MedicalLinks;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.SessionForms;
using Catalog.Domain.SessionForms;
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
        Guid[] ids = [.. forms.Select(f => f.Id)];
        Dictionary<Guid, SessionFormVersion> latest = await db.LatestSessionFormVersions().AsNoTracking()
            .Where(v => ids.Contains(v.SessionFormId)).ToDictionaryAsync(v => v.SessionFormId, ct);
        Func<ReferenceDefinition, SessionFormVersion, SessionForm> read = await ReaderAsync(ids, ct);
        return
        [
            .. forms.Where(f => latest.ContainsKey(f.Id)).Select(f => read(f, latest[f.Id])).OrderByDescending(f => f.IsSharedDefault)
                .Select(f => new FittingSessionForm(f, offered.Contains(f.Id) || f.Discipline is { } discipline && disciplines.Contains(discipline.Id))),
        ];
    }

    public async Task<IReadOnlyDictionary<HeldSessionForm, SessionForm>> GetManyAsync(
        IReadOnlyCollection<HeldSessionForm> held, CancellationToken ct = default)
    {
        Guid[] ids = [.. held.Select(h => h.SessionFormId).Distinct()];
        if (ids.Length == 0)
        {
            return new Dictionary<HeldSessionForm, SessionForm>();
        }

        var published = (await db.SessionFormVersions.AsNoTracking().Where(v => ids.Contains(v.SessionFormId))
            .Select(v => new { v.SessionFormId, v.Number, v.ReachesRunningIeps }).ToListAsync(ct)).ToLookup(v => v.SessionFormId);

        // What an IEP asks: the higher of the version that it holds and the latest one that reaches the running IEPs.
        var asked = held.Distinct().Where(h => published[h.SessionFormId].Any()).ToDictionary(h => h, h => h.VersionNumber is { } own
            ? published[h.SessionFormId].Where(v => v.ReachesRunningIeps).Select(v => v.Number).Append(own).Max()
            : published[h.SessionFormId].Max(v => v.Number));
        int[] numbers = [.. asked.Values.Distinct()];
        Dictionary<(Guid, int), SessionFormVersion> versions = await db.SessionFormVersions.AsNoTracking()
            .Where(v => ids.Contains(v.SessionFormId) && numbers.Contains(v.Number)).ToDictionaryAsync(v => (v.SessionFormId, v.Number), ct);
        Dictionary<Guid, ReferenceDefinition> forms = await db.Definitions.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        Func<ReferenceDefinition, SessionFormVersion, SessionForm> read = await ReaderAsync(ids, ct);
        return asked.ToDictionary(a => a.Key, a => read(forms[a.Key.SessionFormId], versions[(a.Key.SessionFormId, a.Value)]));
    }

    /// <summary>Reads each of these forms with a version of it.</summary>
    private async Task<Func<ReferenceDefinition, SessionFormVersion, SessionForm>> ReaderAsync(Guid[] ids, CancellationToken ct)
    {
        Dictionary<Guid, EntryName> linked = await db.Definitions.AsNoTracking()
            .Where(d => db.DefinitionLinks.Any(l => l.TargetId == d.Id && ids.Contains(l.SourceId)))
            .ToDictionaryAsync(d => d.Id, d => new EntryName(d.Id, d.Code, d.NameAr, d.NameEn), ct);
        ILookup<Guid, LinkedAgeRange> ageRanges = await AgeRangeReader.OfAsync(db, ids, ct);
        return (form, version) => Read(form, version, linked, [.. ageRanges[form.Id]]);
    }

    private static SessionForm Read(
        ReferenceDefinition form, SessionFormVersion version, Dictionary<Guid, EntryName> linked, IReadOnlyList<LinkedAgeRange> ageRanges)
    {
        JsonObject attributes = DefinitionAttributes.Parse(form.Attributes);
        var content = SessionFormContent.Of(version);
        EntryName? discipline = Linked(A.Discipline);
        return new SessionForm(
            form.Id, form.Code, form.NameAr, form.NameEn, discipline is null, discipline, Linked(A.Category), Linked(A.Diagnosis),
            content.Questions, content.RequiredAttachments, form.ReviewedAt is not null, ageRanges, version.Number);

        EntryName? Linked(string name) => attributes[name]?.GetValue<string>() is { } id ? linked[Guid.Parse(id)] : null;
    }
}
