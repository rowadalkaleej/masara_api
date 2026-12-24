using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Application.Features.Gaps;
using Catalog.Application.Features.StandardSet;
using Catalog.Contracts;
using Catalog.Contracts.MedicalLinks;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.StandardSet;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.MedicalLinks;

internal sealed class GetMedicalLinksHandler(CatalogDbContext db) : IQueryHandler<GetMedicalLinksQuery, MedicalLinksPage>
{
    public async Task<Result<MedicalLinksPage>> HandleAsync(GetMedicalLinksQuery query, CancellationToken ct = default) =>
        await MedicalLinkReader.FindAsync(db, query.Type, query.Id, ct) is { } medical
            ? await MedicalLinkReader.PageAsync(db, medical, ct)
            : MedicalLinkReader.NotFound(query.Type);
}

/// <summary>Changes one link through the engine, as an edit of the entry that stores it, so it is checked and audited the
/// same: a session form names its category or diagnosis itself, and the category or diagnosis holds its other links.</summary>
internal sealed class SetMedicalLinkHandler(CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine)
    : ICommandHandler<SetMedicalLinkCommand, MedicalLinksPage>
{
    public async Task<Result<MedicalLinksPage>> HandleAsync(SetMedicalLinkCommand command, CancellationToken ct = default)
    {
        if (await MedicalLinkReader.FindAsync(db, command.Type, command.Id, ct) is not { } medical)
        {
            return MedicalLinkReader.NotFound(command.Type);
        }

        if (await db.Definitions.AsNoTracking().FirstOrDefaultAsync(d => d.Id == command.EntryId, ct) is not { } entry)
        {
            return Error.NotFound("catalog.medical_links.entry_not_found", "The catalog entry was not found.");
        }

        if (!CatalogDefinitions.MedicalLinkKinds.Contains(entry.Type))
        {
            return Error.BadRequest("catalog.medical_links.kind_not_allowed", "A category or diagnosis is not linked to entries of this kind.");
        }

        IReadOnlyList<MedicalLink> links = await MedicalLinkReader.LinksAsync(db, MedicalLinkReader.WithCategory(medical), ct);
        MedicalLink[] ofEntry = [.. links.Where(l => l.EntryId == entry.Id)];
        if (!command.Linked && ofEntry.Any(l => l.MedicalId != medical.Id))
        {
            return Error.Conflict("catalog.medical_links.inherited", "This link is inherited from the category. Remove it there.");
        }

        // An inherited link is there already: the diagnosis does not get a second one of its own.
        if (command.Linked == ofEntry.Length > 0)
        {
            return await MedicalLinkReader.PageAsync(db, medical, ct);
        }

        if (command.Linked && !(await EffectiveStatus.ComputeAsync(db.Definitions, [entry], ct))[entry.Id])
        {
            return Error.BadRequest("catalog.medical_links.entry_inactive", "The catalog entry is inactive.");
        }

        Result<DefinitionDetails> saved = entry.Type == CatalogDefinitions.SessionForm
            ? await NameOnFormAsync(entry, medical, command.Linked, ct)
            : await SetLinkAsync(medical, entry, [.. links.Where(l => l.MedicalId == medical.Id)], command.Linked, ct);
        return saved.IsSuccess ? await MedicalLinkReader.PageAsync(db, medical, ct) : saved.Error;
    }

    private Task<Result<DefinitionDetails>> SetLinkAsync(
        ReferenceDefinition medical, ReferenceDefinition entry, IReadOnlyList<MedicalLink> own, bool linked, CancellationToken ct)
    {
        string name = CatalogDefinitions.Registry.Get(medical.Type).Links.Single(l => l.TargetType == entry.Type).Name;
        IEnumerable<Guid> others = own.Where(l => l.Name == name && l.EntryId != entry.Id).Select(l => l.EntryId);
        DefinitionInput input = InputOf(medical) with
        {
            Links = new Dictionary<string, IReadOnlyList<Guid>> { [name] = linked ? [.. others, entry.Id] : [.. others] },
        };
        return engine.UpdateAsync(medical.Type, medical.Id, input, medical.Version, ct);
    }

    /// <summary>A form names one category or diagnosis at most. It is not taken from the one it has: that would remove a
    /// link on a page nobody is looking at.</summary>
    private async Task<Result<DefinitionDetails>> NameOnFormAsync(ReferenceDefinition form, ReferenceDefinition medical, bool linked, CancellationToken ct)
    {
        DefinitionInput input = InputOf(form);
        string name = medical.Type == CatalogDefinitions.MedicalCategory ? "category" : "diagnosis";
        if (linked)
        {
            if ((input.Attributes!["category"] ?? input.Attributes["diagnosis"])?.GetValue<string>() is { } other)
            {
                EntryName linkedTo = await db.Definitions.AsNoTracking().Where(d => d.Id == Guid.Parse(other))
                    .Select(d => new EntryName(d.Id, d.Code, d.NameAr, d.NameEn)).FirstAsync(ct);
                return Error.Conflict("catalog.medical_links.session_form_linked", "The form is linked to another category or diagnosis. Remove that link first.")
                    .WithExtension("linkedTo", linkedTo);
            }

            input.Attributes[name] = medical.Id.ToString();
        }
        else
        {
            input.Attributes!.Remove(name);
        }

        return await engine.UpdateAsync(form.Type, form.Id, input, form.Version, ct);
    }

    /// <summary>The entry as an edit form would send it back unchanged. Link sets left out stay as they are.</summary>
    private static DefinitionInput InputOf(ReferenceDefinition entry) => new()
    {
        NameAr = entry.NameAr,
        NameEn = entry.NameEn,
        DescriptionAr = entry.DescriptionAr,
        DescriptionEn = entry.DescriptionEn,
        ParentId = entry.ParentId,
        Attributes = DefinitionAttributes.Parse(entry.Attributes),
    };
}

/// <summary>One link of a category or diagnosis. <paramref name="Name"/> is the set or the attribute that stores it.</summary>
internal sealed record MedicalLink(Guid MedicalId, string Name, Guid EntryId);

/// <summary>The one reading of what categories and diagnoses are linked to, whichever side stores the link.</summary>
internal static class MedicalLinkReader
{
    public static Error NotFound(string type) =>
        Error.NotFound($"{CatalogDefinitions.Registry.Get(type).ErrorPrefix}.not_found", "The definition was not found.");

    public static Task<ReferenceDefinition?> FindAsync(CatalogDbContext db, string type, Guid id, CancellationToken ct) =>
        db.Definitions.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Type == type, ct);

    /// <summary>Whose links count for one category or diagnosis: its own, and for a diagnosis its category's.</summary>
    public static Guid[] WithCategory(ReferenceDefinition medical) => medical.ParentId is { } category ? [medical.Id, category] : [medical.Id];

    /// <summary>The links stored for these categories and diagnoses themselves, nothing inherited.</summary>
    public static async Task<IReadOnlyList<MedicalLink>> LinksAsync(CatalogDbContext db, IReadOnlyCollection<Guid> medicalIds, CancellationToken ct)
    {
        Guid[] ids = [.. medicalIds];
        List<DefinitionLink> rows = await db.DefinitionLinks.AsNoTracking()
            .Where(l => ids.Contains(l.SourceType == CatalogDefinitions.SessionForm ? l.TargetId : l.SourceId)).ToListAsync(ct);
        return
        [
            .. rows.Select(l => l.SourceType == CatalogDefinitions.SessionForm
                ? new MedicalLink(l.TargetId, l.Name, l.SourceId)
                : new MedicalLink(l.SourceId, l.Name, l.TargetId)),
        ];
    }

    /// <summary>Every entry linked to one of the diagnoses, to their categories or to the category: what each later step is
    /// offered on top of the standard set.</summary>
    public static async Task<HashSet<Guid>> LinkedToAsync(CatalogDbContext db, IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, CancellationToken ct)
    {
        Guid[] diagnoses = [.. diagnosisIds];
        List<Guid> medical = await db.Definitions.AsNoTracking()
            .Where(d => diagnoses.Contains(d.Id) && d.Type == CatalogDefinitions.MedicalDiagnosis).Select(d => d.ParentId!.Value).ToListAsync(ct);
        medical.AddRange(diagnoses);
        if (categoryId is { } category)
        {
            medical.Add(category);
        }

        return [.. (await LinksAsync(db, medical, ct)).Select(l => l.EntryId)];
    }

    public static async Task<MedicalLinksPage> PageAsync(CatalogDbContext db, ReferenceDefinition medical, CancellationToken ct)
    {
        IReadOnlyList<MedicalLink> links = await LinksAsync(db, WithCategory(medical), ct);
        HashSet<Guid> inherited = [.. links.Where(l => l.MedicalId != medical.Id).Select(l => l.EntryId)];
        Guid[] ids = [.. links.Select(l => l.EntryId)];
        ILookup<string, StandardEntry> entries = await StandardEntries.ReadAsync(db, db.Definitions.AsNoTracking().Where(d => ids.Contains(d.Id)), ct);
        return new MedicalLinksPage(
        [
            .. CatalogDefinitions.MedicalLinkKinds.Select(type => new LinkedKind(type, CatalogDefinitions.Registry.Get(type).Segment,
            [
                .. entries[type].Select(e => new LinkedEntry(
                    e.Id, e.Code, e.NameAr, e.NameEn, e.ParentId, e.IsActive, e.IsEffectivelyActive, e.IsReviewed, e.Attributes, inherited.Contains(e.Id))),
            ])),
        ],
        [.. (await CatalogGapReader.ReadAsync(db, medical.Id, ct)).Select(g => g.Gap)]);
    }
}
