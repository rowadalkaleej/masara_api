using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace BuildingBlocks.Definitions;

/// <summary>The definition types of one module, registered under its marker type.</summary>
public sealed class DefinitionCatalog<TModule>(DefinitionTypeRegistry registry)
{
    public DefinitionTypeRegistry Registry { get; } = registry;
}

/// <summary>
/// The common rules of every organization-wide definition (requirements §1): create, edit, status, review, reorder,
/// delete-when-unused, links, revisions, lists and pickers. One instance per request, over the module's own
/// <typeparamref name="TContext"/>; the module's handlers are thin wrappers so each closed message type has its own
/// handler class in the module's assembly.
/// </summary>
public sealed partial class DefinitionEngine<TModule, TContext>(
    TContext db,
    DefinitionCatalog<TModule> catalog,
    IDefinitionDirectory directory,
    IEnumerable<IDefinitionUsageProvider> usageProviders,
    IEnumerable<IDefinitionRule> rules,
    IEnumerable<IDefinitionWarnings> warnings,
    ICurrentUser currentUser,
    IUserNameLookup userNames,
    TimeProvider clock)
    where TContext : DbContext
{
    private IQueryable<ReferenceDefinition> All => db.Set<ReferenceDefinition>();

    // ---------------------------------------------------------------- queries

    public async Task<Result<PageResponse<DefinitionListItem>>> ListAsync(string type, DefinitionListFilter filter, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        IQueryable<ReferenceDefinition> rows = All.AsNoTracking().Where(d => d.Type == spec.Key);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string pattern = $"%{EscapeLike(filter.Search.Trim())}%";
            rows = rows.Where(d => EF.Functions.ILike(d.Code, pattern) || EF.Functions.ILike(d.NameAr, pattern) || EF.Functions.ILike(d.NameEn, pattern));
        }

        if (filter.Active is { } active)
        {
            DefinitionStatus status = active ? DefinitionStatus.Active : DefinitionStatus.Inactive;
            rows = rows.Where(d => d.Status == status);
        }

        if (spec.Reviewable && filter.Review is { } review)
        {
            rows = review.Equals("needed", StringComparison.OrdinalIgnoreCase) ? rows.Where(d => d.ReviewedAt == null)
                : review.Equals("done", StringComparison.OrdinalIgnoreCase) ? rows.Where(d => d.ReviewedAt != null)
                : rows;
        }

        if (filter.ParentId is { } parentId)
        {
            rows = rows.Where(d => d.ParentId == parentId);
        }
        else if (filter.RootsOnly)
        {
            rows = rows.Where(d => d.ParentId == null);
        }

        if (filter.AncestorId is { } ancestorId)
        {
            HashSet<Guid> below = await EffectiveStatus.DescendantsAsync(All, ancestorId, ct);
            Guid[] ids = [.. below];
            rows = rows.Where(d => ids.Contains(d.Id));
        }

        foreach ((string name, string value) in filter.Attributes)
        {
            if (!spec.FilterAttributes.Contains(name, StringComparer.Ordinal) || spec.Attribute(name) is not { } attribute
                || FilterJson(attribute, value) is not { } contained)
            {
                continue;
            }

            rows = rows.Where(d => EF.Functions.JsonContains(d.Attributes, contained));
        }

        rows = Sort(rows, filter.Sort, spec);
        (int page, int pageSize) = PageResponse<DefinitionListItem>.Normalize(filter.Page, filter.PageSize);
        int total = await rows.CountAsync(ct);
        if (!PageWindow.TrySkip(page, pageSize, out int skip))
        {
            return PageResponse<DefinitionListItem>.Empty(page, pageSize, total);
        }

        List<ReferenceDefinition> items = await rows.Skip(skip).Take(pageSize).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(All, items, ct);
        Guid[] pageIds = [.. items.Select(i => i.Id)];
        Dictionary<Guid, int> childCounts = await All.AsNoTracking().Where(d => d.ParentId != null && pageIds.Contains(d.ParentId.Value))
            .GroupBy(d => d.ParentId!.Value).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        Func<Guid, IReadOnlyDictionary<string, IReadOnlyList<DefinitionSummary>>> linksOf = await ListedLinksAsync(spec, pageIds, ct);

        return new PageResponse<DefinitionListItem>(
            [.. items.Select(d => new DefinitionListItem(
                d.Id, d.Code, d.NameAr, d.NameEn, d.ParentId, d.Sequence, d.IsActive, effective[d.Id], d.ReviewedAt is not null,
                d.Revision, childCounts.GetValueOrDefault(d.Id), JsonElement.Parse(d.Attributes), d.CreatedAt) { Links = linksOf(d.Id) })],
            page, pageSize, total);
    }

    public async Task<Result<DefinitionDetails>> GetAsync(string type, Guid id, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        return await All.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Type == spec.Key, ct) is { } definition
            ? await DetailsAsync(spec, definition, ct)
            : NotFound(spec);
    }

    public async Task<Result<IReadOnlyList<DefinitionSummary>>> LookupAsync(LookupQuery query, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(query.Type) is not { } spec)
        {
            return UnknownType;
        }

        IQueryable<ReferenceDefinition> rows = All.AsNoTracking().Where(d => d.Type == spec.Key);
        int limit = Math.Clamp(query.Limit, 1, 500);
        if (query.Ids is { Count: > 0 } ids)
        {
            // Bounded like a search: a picker resolves at most one page of selected ids per call.
            Guid[] wanted = [.. ids.Distinct().Take(500)];
            rows = rows.Where(d => wanted.Contains(d.Id));
            limit = wanted.Length;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                string pattern = $"%{EscapeLike(query.Search.Trim())}%";
                rows = rows.Where(d => EF.Functions.ILike(d.Code, pattern) || EF.Functions.ILike(d.NameAr, pattern) || EF.Functions.ILike(d.NameEn, pattern));
            }

            if (query.ParentId is { } parentId)
            {
                rows = rows.Where(d => d.ParentId == parentId);
            }

            if (query.AncestorId is { } ancestorId)
            {
                Guid[] below = [.. await EffectiveStatus.DescendantsAsync(All, ancestorId, ct)];
                rows = rows.Where(d => below.Contains(d.Id));
            }

            if (!query.IncludeInactive)
            {
                rows = rows.Where(d => d.Status == DefinitionStatus.Active);
            }
        }

        List<ReferenceDefinition> items = await rows.OrderBy(d => d.ParentId).ThenBy(d => d.Sequence).ThenBy(d => d.Code)
            .Take(limit * 2).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(All, items, ct);
        return Result.Success<IReadOnlyList<DefinitionSummary>>(
        [
            .. items.Select(d => d.ToSummary(effective[d.Id]))
                .Where(s => query.IncludeInactive || query.Ids is { Count: > 0 } || s.IsEffectivelyActive)
                .Take(limit),
        ]);
    }

    /// <summary>The definitions with these ids, whatever their type. They are read with everything above them, so that it takes
    /// no second query to tell their effective status.</summary>
    public async Task<IReadOnlyList<DefinitionSummary>> NameAsync(Guid[] ids, CancellationToken ct)
    {
        string table = db.DefinitionsTable();
        string sql = $$"""
            WITH RECURSIVE found AS (
                SELECT "Id", "ParentId" FROM {{table}} WHERE "Id" = ANY ({0})
                UNION
                SELECT above."Id", above."ParentId" FROM {{table}} above JOIN found ON above."Id" = found."ParentId")
            SELECT d.*, d.xmin FROM {{table}} d WHERE d."Id" IN (SELECT "Id" FROM found)
            """;
        List<ReferenceDefinition> rows = await db.Set<ReferenceDefinition>().FromSqlRaw(sql, ids).AsNoTracking().ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(All, rows, ct);
        return
        [
            .. rows.Where(d => ids.Contains(d.Id)).OrderBy(d => d.Type, StringComparer.Ordinal).ThenBy(d => d.Code, StringComparer.Ordinal)
                .Select(d => d.ToSummary(effective[d.Id])),
        ];
    }

    public async Task<Result<IReadOnlyList<UsageCount>>> UsageAsync(string type, Guid id, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (!await All.AnyAsync(d => d.Id == id && d.Type == spec.Key, ct))
        {
            return NotFound(spec);
        }

        return Result.Success(await CountUsageAsync(spec, id, ct));
    }

    public async Task<Result<IReadOnlyList<DefinitionRevisionItem>>> RevisionsAsync(string type, Guid id, int? revision, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (!await All.AnyAsync(d => d.Id == id && d.Type == spec.Key, ct))
        {
            return NotFound(spec);
        }

        List<DefinitionRevision> revisions = await db.Set<DefinitionRevision>().AsNoTracking()
            .Where(r => r.DefinitionId == id && (revision == null || r.Revision == revision))
            .OrderByDescending(r => r.Revision).ToListAsync(ct);
        if (revision is not null && revisions.Count == 0)
        {
            return Error.NotFound($"{spec.ErrorPrefix}.revision_not_found", "That revision does not exist.");
        }

        IReadOnlyDictionary<Guid, UserDisplayName> names = await userNames.GetNamesAsync(revisions.Where(r => r.CreatedBy != null).Select(r => r.CreatedBy!.Value), ct);
        return Result.Success<IReadOnlyList<DefinitionRevisionItem>>(
        [
            .. revisions.Select(r =>
            {
                UserDisplayName? author = r.CreatedBy is { } by ? names.GetValueOrDefault(by) : null;
                return new DefinitionRevisionItem(
                    r.Revision, JsonElement.Parse(r.Content), r.ChangeNote, r.CreatedAt, r.CreatedBy, author?.Name, author?.NameEn);
            }),
        ]);
    }

    // ---------------------------------------------------------------- commands

    public Task<Result<DefinitionDetails>> CreateAsync(string type, DefinitionInput input, CancellationToken ct) =>
        CreateAsync(type, input, DefinitionOrigin.ByHand, ct);

    public async Task<Result<DefinitionDetails>> CreateAsync(string type, DefinitionInput input, DefinitionOrigin origin, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        Result<ReferenceDefinition> created = await AddAsync(spec, input, new DefinitionBatch(origin), ct);
        if (created.IsFailure)
        {
            return created.Error;
        }

        await db.SaveChangesAsync(ct);
        return await DetailsAsync(spec, created.Value!, ct);
    }

    /// <summary>Creates one of many definitions, with the checks of any other, and answers its id only. The caller saves the
    /// batch.</summary>
    public async Task<Result<Guid>> CreateAsync(string type, DefinitionInput input, DefinitionBatch batch, CancellationToken ct) =>
        catalog.Registry.ByKey(type) is { } spec ? IdOf(await AddAsync(spec, input, batch, ct)) : UnknownType;

    private async Task<Result<ReferenceDefinition>> AddAsync(DefinitionTypeSpec spec, DefinitionInput input, DefinitionBatch batch, CancellationToken ct)
    {
        List<FieldError> errors = [];
        string code = ReferenceDefinition.NormalizeCode(input.Code ?? string.Empty);
        if (!CodePattern().IsMatch(code))
        {
            errors.Add(new FieldError("code", $"{spec.ErrorPrefix}.code_invalid", "2 to 30 characters: A–Z, 0–9, '-' or '_'."));
        }

        var id = Guid.CreateVersion7();
        Prepared? prepared = await PrepareAsync(spec, null, id, input, batch, errors, ct);
        if (errors.Count > 0 || prepared is null)
        {
            return new ValidationError(errors);
        }

        if (!batch.Codes.TryGetValue(spec.Key, out HashSet<string>? codes))
        {
            batch.Codes[spec.Key] = codes = [.. await All.Where(d => d.Type == spec.Key).Select(d => d.Code).ToListAsync(ct)];
        }

        if (codes.Contains(code))
        {
            return Error.Conflict($"{spec.ErrorPrefix}.code_taken", "Another definition of this type already uses this code.");
        }

        if (await NameTakenAsync(spec, null, input.ParentId, prepared, batch, ct) is { } nameError)
        {
            return nameError;
        }

        if (await RunRulesAsync(spec, null, id, input.ParentId, prepared, batch, ct) is { } ruleError)
        {
            return ruleError;
        }

        int sequence = batch.LastSequences.TryGetValue((spec.Key, input.ParentId), out int last)
            ? last + 1
            : await NextSequenceAsync(spec, input.ParentId, ct);
        var definition = ReferenceDefinition.CreateWithId(id, spec.Key, code, input.ParentId, sequence, clock.GetUtcNow(), currentUser.UserId);
        definition.SetContent(prepared.NameAr, prepared.NameEn, input.DescriptionAr, input.DescriptionEn, DefinitionAttributes.Serialize(prepared.Attributes.Values));
        if (spec.ReviewsImportsOnly && batch.Origin == DefinitionOrigin.ByHand)
        {
            definition.MarkReviewed(currentUser.UserId, clock.GetUtcNow());
        }

        db.Add(definition);
        await ApplyLinksAsync(spec, definition, prepared, ct);
        if (spec.Revisioned)
        {
            db.Add(DefinitionRevision.Create(definition.Id, 1, RevisionContent(definition), input.ChangeNote, clock.GetUtcNow(), currentUser.UserId));
        }

        batch.Added(definition);
        return definition;
    }

    public Task<Result<DefinitionDetails>> UpdateAsync(string type, Guid id, DefinitionInput input, uint? expectedVersion, CancellationToken ct) =>
        UpdateAsync(type, id, input, expectedVersion, DefinitionOrigin.ByHand, ct);

    public async Task<Result<DefinitionDetails>> UpdateAsync(
        string type, Guid id, DefinitionInput input, uint? expectedVersion, DefinitionOrigin origin, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        Result<ReferenceDefinition> changed = await ChangeAsync(spec, id, input, expectedVersion, new DefinitionBatch(origin), ct);
        return changed.IsSuccess ? await DetailsAsync(spec, changed.Value!, ct) : changed.Error;
    }

    /// <summary>Changes one of many definitions, with the checks of any other, and answers its id only. It saves the batch up
    /// to and with this change.</summary>
    public async Task<Result<Guid>> UpdateAsync(string type, Guid id, DefinitionInput input, DefinitionBatch batch, CancellationToken ct) =>
        catalog.Registry.ByKey(type) is { } spec ? IdOf(await ChangeAsync(spec, id, input, null, batch, ct)) : UnknownType;

    private async Task<Result<ReferenceDefinition>> ChangeAsync(
        DefinitionTypeSpec spec, Guid id, DefinitionInput input, uint? expectedVersion, DefinitionBatch batch, CancellationToken ct)
    {
        await SaveNewAsync(batch, ct);
        if (input.Links?.Keys.Any(name => spec.Link(name) is { IsInverse: true }) == true)
        {
            // These links are rows of the other definitions that name this one, and may be all that is written.
            await db.KeepDefinitionsAsync([id], ct);
        }

        if (await FindAsync(spec, id, ct) is not { } definition)
        {
            return NotFound(spec);
        }

        if (expectedVersion is { } expected && expected != definition.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        List<FieldError> errors = [];
        if (input.Code is { } code && !string.IsNullOrWhiteSpace(code) && ReferenceDefinition.NormalizeCode(code) != definition.Code)
        {
            errors.Add(new FieldError("code", $"{spec.ErrorPrefix}.code_immutable", "The code cannot be changed."));
        }

        Prepared? prepared = await PrepareAsync(spec, definition, id, input, batch, errors, ct);
        if (errors.Count > 0 || prepared is null)
        {
            return new ValidationError(errors);
        }

        if (await NameTakenAsync(spec, id, input.ParentId, prepared, batch, ct) is { } nameError)
        {
            return nameError;
        }

        if (await RunRulesAsync(spec, definition, id, input.ParentId, prepared, batch, ct) is { } ruleError)
        {
            return ruleError;
        }

        Guid? formerParent = definition.ParentId;
        bool moved = formerParent != input.ParentId;
        if (moved)
        {
            definition.MoveTo(input.ParentId, await NextSequenceAsync(spec, input.ParentId, ct));
            await RenumberAsync(spec, formerParent, definition.Id, ct);
        }

        bool contentChanged = definition.SetContent(prepared.NameAr, prepared.NameEn, input.DescriptionAr, input.DescriptionEn,
            DefinitionAttributes.Serialize(prepared.Attributes.Values));
        bool linksChanged = await ApplyLinksAsync(spec, definition, prepared, ct);

        if (batch.Origin == DefinitionOrigin.Loaded)
        {
            definition.ClearReview();
        }

        if (contentChanged || linksChanged || moved)
        {
            ClearReviewAfterEdit(definition);
            if (spec.Revisioned)
            {
                definition.BumpRevision();
                db.Add(DefinitionRevision.Create(definition.Id, definition.Revision, RevisionContent(definition), input.ChangeNote, clock.GetUtcNow(), currentUser.UserId));
            }
        }

        await db.SaveChangesAsync(ct);
        batch.Changed(definition, formerParent, moved && HasChildren(spec));
        return definition;
    }

    public async Task<Result<DefinitionDetails>> SetStatusAsync(string type, Guid id, bool active, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        Result<ReferenceDefinition> changed = await ChangeStatusAsync(spec, id, active, new DefinitionBatch(DefinitionOrigin.ByHand), ct);
        return changed.IsSuccess ? await DetailsAsync(spec, changed.Value!, ct) : changed.Error;
    }

    /// <summary>Changes the state of one of many definitions, and answers its id only. It saves the batch up to and with this
    /// change.</summary>
    public async Task<Result<Guid>> SetStatusAsync(string type, Guid id, bool active, DefinitionBatch batch, CancellationToken ct) =>
        catalog.Registry.ByKey(type) is { } spec ? IdOf(await ChangeStatusAsync(spec, id, active, batch, ct)) : UnknownType;

    private async Task<Result<ReferenceDefinition>> ChangeStatusAsync(DefinitionTypeSpec spec, Guid id, bool active, DefinitionBatch batch, CancellationToken ct)
    {
        await SaveNewAsync(batch, ct);
        if (await FindAsync(spec, id, ct) is not { } definition)
        {
            return NotFound(spec);
        }

        DefinitionStatus status = active ? DefinitionStatus.Active : DefinitionStatus.Inactive;
        if (definition.Status != status)
        {
            foreach (IDefinitionRule rule in RulesOf(spec))
            {
                if (await rule.CheckStatusAsync(definition, active, ct) is { } error)
                {
                    return error;
                }
            }

            definition.SetStatus(status);
            await db.SaveChangesAsync(ct);
            batch.Changed(definition, definition.ParentId, HasChildren(spec));
        }

        return definition;
    }

    public async Task<Result<DefinitionDetails>> ReviewAsync(string type, Guid id, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (!spec.Reviewable)
        {
            return Error.BadRequest($"{spec.ErrorPrefix}.not_reviewable", "This definition type has no review.");
        }

        if (await All.FirstOrDefaultAsync(d => d.Id == id && d.Type == spec.Key, ct) is not { } definition)
        {
            return NotFound(spec);
        }

        if (!spec.ReviewsImportsOnly || definition.ReviewedAt is null)
        {
            definition.MarkReviewed(currentUser.UserId, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
        }

        return await DetailsAsync(spec, definition, ct);
    }

    public async Task<Result> DeleteAsync(string type, Guid id, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        // Before the uses are counted: a save that names the definition is either counted, or does not find it.
        await db.LockDefinitionAsync(id, ct);
        if (await All.FirstOrDefaultAsync(d => d.Id == id && d.Type == spec.Key, ct) is not { } definition)
        {
            return NotFound(spec);
        }

        if (RulesOf(spec).Select(r => r.CheckDelete(definition)).FirstOrDefault(e => e is not null) is { } refused)
        {
            return refused;
        }

        IReadOnlyList<UsageCount> usage = await CountUsageAsync(spec, id, ct);
        if (usage.Sum(u => u.Count) > 0)
        {
            return Error.Conflict($"{spec.ErrorPrefix}.in_use", "This definition is in use. Deactivate it instead.")
                .WithExtension("usage", usage);
        }

        foreach (IDefinitionRule rule in RulesOf(spec))
        {
            await rule.ApplyDeleteAsync(definition, ct);
        }

        await db.Set<DefinitionLink>().Where(l => l.SourceId == id).ExecuteDeleteAsync(ct);
        db.Remove(definition);
        await db.SaveChangesAsync(ct);
        await RenumberAsync(spec, definition.ParentId, null, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> ReorderAsync(string type, Guid? parentId, IReadOnlyList<Guid> orderedIds, CancellationToken ct)
    {
        if (catalog.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (!spec.Ordered)
        {
            return Error.BadRequest($"{spec.ErrorPrefix}.not_ordered", "This definition type has no display order.");
        }

        List<ReferenceDefinition> siblings = await All.Where(d => d.Type == spec.Key && d.ParentId == parentId).ToListAsync(ct);
        if (orderedIds.Count != siblings.Count || orderedIds.Distinct().Count() != orderedIds.Count
            || !siblings.All(s => orderedIds.Contains(s.Id)))
        {
            return new ValidationError([new FieldError("ids", $"{spec.ErrorPrefix}.sequence_invalid", "The order must list every sibling exactly once.")]);
        }

        for (int i = 0; i < orderedIds.Count; i++)
        {
            ReferenceDefinition sibling = siblings.First(s => s.Id == orderedIds[i]);
            if (sibling.Sequence != i + 1)
            {
                sibling.SetSequence(i + 1);
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ---------------------------------------------------------------- internals

    public sealed record LookupQuery(string Type, string? Search, Guid? ParentId, Guid? AncestorId, bool IncludeInactive, IReadOnlyList<Guid>? Ids, int Limit);

    private sealed record Prepared(
        string NameAr,
        string NameEn,
        NormalizedAttributes Attributes,
        IReadOnlyDictionary<string, IReadOnlyList<Guid>> Links,
        IReadOnlyDictionary<string, IReadOnlyList<Guid>> AllLinks,
        IReadOnlyList<DefinitionLink> Rows);

    private static readonly Error UnknownType = Error.NotFound("common.not_found", "The requested resource was not found.");

    private static Error NotFound(DefinitionTypeSpec spec) => Error.NotFound($"{spec.ErrorPrefix}.not_found", "The definition was not found.");

    private static Result<Guid> IdOf(Result<ReferenceDefinition> written) => written.IsSuccess ? written.Value!.Id : written.Error;

    /// <summary>To change it. One that is tracked already is not read again.</summary>
    private async Task<ReferenceDefinition?> FindAsync(DefinitionTypeSpec spec, Guid id, CancellationToken ct) =>
        await db.FindAsync<ReferenceDefinition>([id], ct) is { } found && found.Type == spec.Key ? found : null;

    /// <summary>Before a change, so that it is checked against the new definitions of its batch too.</summary>
    private async Task SaveNewAsync(DefinitionBatch batch, CancellationToken ct)
    {
        if (batch.HasNew)
        {
            await db.SaveChangesAsync(ct);
            batch.Saved();
        }
    }

    private bool HasChildren(DefinitionTypeSpec spec) => catalog.Registry.All.Any(t => t.ParentTypes.Contains(spec.Key, StringComparer.Ordinal));

    private IEnumerable<IDefinitionRule> RulesOf(DefinitionTypeSpec spec) => rules.Where(r => string.Equals(r.Type, spec.Key, StringComparison.Ordinal));

    [GeneratedRegex("^[A-Z0-9_-]{2,30}$")]
    private static partial Regex CodePattern();

    /// <summary>Common field checks, parent, attributes and links. Adds field errors; returns null when the input
    /// cannot be prepared at all.</summary>
    private async Task<Prepared?> PrepareAsync(
        DefinitionTypeSpec spec, ReferenceDefinition? existing, Guid id, DefinitionInput input, DefinitionBatch batch, List<FieldError> errors, CancellationToken ct)
    {
        DefinitionBatch.Directory known = new(batch, directory, db);
        string nameAr = (input.NameAr ?? string.Empty).Trim();
        string nameEn = (input.NameEn ?? string.Empty).Trim();
        CheckText(errors, "nameAr", nameAr, ReferenceDefinition.NameMaxLength, required: true);
        CheckText(errors, "nameEn", nameEn, ReferenceDefinition.NameMaxLength, required: true);
        CheckText(errors, "descriptionAr", input.DescriptionAr, ReferenceDefinition.DescriptionMaxLength, required: false);
        CheckText(errors, "descriptionEn", input.DescriptionEn, ReferenceDefinition.DescriptionMaxLength, required: false);
        if (input.ChangeNote is { Length: > 500 })
        {
            errors.Add(new FieldError("changeNote", "validation.too_long", "At most 500 characters."));
        }

        errors.AddRange(await ParentErrorsAsync(spec, existing, id, input.ParentId, batch, ct));

        JsonObject? previous = existing is null ? null : DefinitionAttributes.Parse(existing.Attributes);
        NormalizedAttributes attributes = await DefinitionAttributes.NormalizeAsync(spec, input.Attributes, previous, known, ct);
        errors.AddRange(attributes.Errors);

        Dictionary<string, IReadOnlyList<Guid>> links = new(StringComparer.Ordinal);
        List<DefinitionLink> rows = existing is null ? [] : await LinkRows(spec, existing.Id).ToListAsync(ct);
        Dictionary<string, IReadOnlyList<Guid>> current = existing is null ? [] : LinkSets(spec, existing.Id, rows);
        foreach ((string name, IReadOnlyList<Guid> targets) in input.Links ?? new Dictionary<string, IReadOnlyList<Guid>>())
        {
            if (spec.Link(name) is not { } link)
            {
                errors.Add(new FieldError($"links.{name}", "validation.unknown", $"Unknown link set '{name}'."));
                continue;
            }

            Guid[] distinct = [.. targets.Distinct()];
            if (distinct.Contains(id))
            {
                errors.Add(new FieldError($"links.{name}", $"{spec.ErrorPrefix}.link_self", "A definition cannot link to itself."));
                continue;
            }

            IReadOnlyList<DefinitionSummary> targetsFound = await known.GetManyAsync(distinct, ct);
            IReadOnlyList<Guid> before = current.GetValueOrDefault(name) ?? [];
            foreach (Guid target in distinct)
            {
                DefinitionSummary? summary = targetsFound.FirstOrDefault(f => f.Id == target);
                if (summary is null || !string.Equals(summary.Type, link.TargetType, StringComparison.Ordinal))
                {
                    errors.Add(new FieldError($"links.{name}", "validation.reference_not_found", $"{target} is not a {link.TargetType}."));
                }
                else if (!summary.IsEffectivelyActive && !before.Contains(target))
                {
                    errors.Add(new FieldError($"links.{name}", $"{spec.ErrorPrefix}.link_inactive", $"{summary.Code} is inactive."));
                }
            }

            links[name] = [.. distinct.Order()];
        }

        if (errors.Count > 0)
        {
            return null;
        }

        Dictionary<string, IReadOnlyList<Guid>> all = new(current, StringComparer.Ordinal);
        foreach ((string name, IReadOnlyList<Guid> targets) in links)
        {
            all[name] = targets;
        }

        return new Prepared(nameAr, nameEn, attributes, links, all, rows);
    }

    /// <summary>A content change needs a new review, except on types where only seeded and loaded entries are reviewed.</summary>
    private void ClearReviewAfterEdit(ReferenceDefinition definition)
    {
        if (catalog.Registry.ByKey(definition.Type) is not { ReviewsImportsOnly: true })
        {
            definition.ClearReview();
        }
    }

    private static void CheckText(List<FieldError> errors, string field, string? value, int max, bool required)
    {
        if (required && string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new FieldError(field, "validation.required", "This field is required."));
        }
        else if (value is not null && value.Trim().Length > max)
        {
            errors.Add(new FieldError(field, "validation.too_long", string.Create(CultureInfo.InvariantCulture, $"At most {max} characters.")));
        }
    }

    private async Task<IReadOnlyList<FieldError>> ParentErrorsAsync(
        DefinitionTypeSpec spec, ReferenceDefinition? existing, Guid id, Guid? parentId, DefinitionBatch batch, CancellationToken ct)
    {
        // One that stays under its parent was checked when it came there.
        if (existing is not null && parentId is not null && existing.ParentId == parentId)
        {
            return [];
        }

        // The answer is the same for every definition of the type, unless they are under each other.
        bool shared = existing is null || !spec.ParentTypes.Contains(spec.Key, StringComparer.Ordinal);
        if (shared && batch.ParentErrors.TryGetValue((spec.Key, parentId), out IReadOnlyList<FieldError>? known))
        {
            return known;
        }

        List<FieldError> found = [];
        await CheckParentAsync(spec, existing, id, parentId, found, ct);
        if (shared)
        {
            batch.ParentErrors[(spec.Key, parentId)] = found;
        }

        return found;
    }

    private async Task CheckParentAsync(DefinitionTypeSpec spec, ReferenceDefinition? existing, Guid id, Guid? parentId, List<FieldError> errors, CancellationToken ct)
    {
        if (parentId is not { } pid)
        {
            if (spec.ParentRequired)
            {
                errors.Add(new FieldError("parentId", "validation.required", "This field is required."));
            }

            return;
        }

        if (spec.ParentTypes.Count == 0)
        {
            errors.Add(new FieldError("parentId", "validation.not_allowed", "This definition type has no parent."));
            return;
        }

        ReferenceDefinition? parent = await All.AsNoTracking().FirstOrDefaultAsync(d => d.Id == pid, ct);
        if (parent is null || !spec.ParentTypes.Contains(parent.Type, StringComparer.Ordinal))
        {
            errors.Add(new FieldError("parentId", $"{spec.ErrorPrefix}.parent_invalid", "The parent does not exist or is of the wrong type."));
            return;
        }

        bool nested = parent.Type == spec.Key;
        if (existing is not null && nested && (pid == id || (await EffectiveStatus.DescendantsAsync(All, id, ct)).Contains(pid)))
        {
            errors.Add(new FieldError("parentId", $"{spec.ErrorPrefix}.parent_invalid", "A definition cannot be moved below itself."));
            return;
        }

        if (!(await EffectiveStatus.ComputeAsync(All, [parent], ct))[parent.Id])
        {
            errors.Add(new FieldError("parentId", $"{spec.ErrorPrefix}.parent_inactive", "The parent is inactive."));
            return;
        }

        // Depth of this type's own chain: the parent's same-type ancestors + the parent + this one + this one's subtree.
        if (nested)
        {
            int depth = 2;
            Guid? up = parent.ParentId;
            while (up is { } next && await All.AsNoTracking().Where(d => d.Id == next).Select(d => new { d.Type, d.ParentId }).FirstOrDefaultAsync(ct) is { } row
                   && row.Type == spec.Key && depth <= spec.MaxDepth)
            {
                depth++;
                up = row.ParentId;
            }

            if (existing is not null)
            {
                depth += await SubtreeHeightAsync(spec, id, ct);
            }

            if (depth > spec.MaxDepth)
            {
                errors.Add(new FieldError("parentId", $"{spec.ErrorPrefix}.depth_exceeded",
                    string.Create(CultureInfo.InvariantCulture, $"At most {spec.MaxDepth} levels.")));
            }
        }
    }

    private async Task<int> SubtreeHeightAsync(DefinitionTypeSpec spec, Guid id, CancellationToken ct)
    {
        int height = 0;
        List<Guid> frontier = [id];
        while (frontier.Count > 0 && height < 16)
        {
            Guid[] ids = [.. frontier];
            frontier = await All.AsNoTracking().Where(d => d.Type == spec.Key && d.ParentId != null && ids.Contains(d.ParentId.Value))
                .Select(d => d.Id).ToListAsync(ct);
            if (frontier.Count > 0)
            {
                height++;
            }
        }

        return height;
    }

    private async Task<Error?> NameTakenAsync(DefinitionTypeSpec spec, Guid? id, Guid? parentId, Prepared prepared, DefinitionBatch batch, CancellationToken ct)
    {
        if (!spec.HasUniqueNames)
        {
            return null;
        }

        string ar = EscapeLike(prepared.NameAr);
        string en = EscapeLike(prepared.NameEn);
        bool taken = batch.HasName(spec.Key, parentId, prepared.NameAr, prepared.NameEn)
            || await All.AnyAsync(d => d.Type == spec.Key && d.ParentId == parentId && d.Id != id
                && (EF.Functions.ILike(d.NameAr, ar) || EF.Functions.ILike(d.NameEn, en)), ct);
        return taken ? Error.Conflict($"{spec.ErrorPrefix}.name_taken", "Another definition here already has this name.") : null;
    }

    /// <summary>Asks every rule of the type, and carries out what they bring with the change only when none refuses it.</summary>
    private async Task<Error?> RunRulesAsync(
        DefinitionTypeSpec spec, ReferenceDefinition? existing, Guid id, Guid? parentId, Prepared prepared, DefinitionBatch batch, CancellationToken ct)
    {
        DefinitionRuleContext context = new(
            spec, existing, id, parentId, prepared.Attributes.Values, prepared.AllLinks, new DefinitionBatch.Directory(batch, directory, db));
        List<FieldError> errors = [];
        foreach (IDefinitionRule rule in RulesOf(spec))
        {
            DefinitionRuleResult result = await rule.ValidateAsync(context, ct);
            if (result.Error is { } error)
            {
                return error;
            }

            errors.AddRange(result.FieldErrors);
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        foreach (IDefinitionRule rule in RulesOf(spec))
        {
            await rule.ApplyAsync(context, ct);
        }

        return null;
    }

    private async Task<int> NextSequenceAsync(DefinitionTypeSpec spec, Guid? parentId, CancellationToken ct) =>
        (await All.Where(d => d.Type == spec.Key && d.ParentId == parentId).MaxAsync(d => (int?)d.Sequence, ct) ?? 0) + 1;

    private async Task RenumberAsync(DefinitionTypeSpec spec, Guid? parentId, Guid? except, CancellationToken ct)
    {
        if (!spec.Ordered)
        {
            return;
        }

        List<ReferenceDefinition> siblings = await All.Where(d => d.Type == spec.Key && d.ParentId == parentId && d.Id != except)
            .OrderBy(d => d.Sequence).ToListAsync(ct);
        for (int i = 0; i < siblings.Count; i++)
        {
            if (siblings[i].Sequence != i + 1)
            {
                siblings[i].SetSequence(i + 1);
            }
        }
    }

    /// <summary>The rows of a definition's link sets: its own, and for its inverse sets the owners'.</summary>
    private IQueryable<DefinitionLink> LinkRows(DefinitionTypeSpec spec, Guid id)
    {
        string[] inverse = [.. spec.Links.Select(l => l.InverseOf?.Name).OfType<string>()];
        return db.Set<DefinitionLink>().Where(l => l.SourceId == id || l.TargetId == id && inverse.Contains(l.Name));
    }

    private static Dictionary<string, IReadOnlyList<Guid>> LinkSets(DefinitionTypeSpec spec, Guid id, IReadOnlyList<DefinitionLink> rows) =>
        spec.Links.ToDictionary(link => link.Name, IReadOnlyList<Guid> (link) => link.InverseOf is { } inverse
            ? [.. rows.Where(l => l.TargetId == id && l.SourceType == inverse.SourceType && l.Name == inverse.Name).Select(l => l.SourceId).Order()]
            : [.. rows.Where(l => l.SourceId == id && l.Name == link.Name).Select(l => l.TargetId).Order()], StringComparer.Ordinal);

    /// <summary>Reads the link sets shown in the type's list for a page of rows, each set by code.</summary>
    private async Task<Func<Guid, IReadOnlyDictionary<string, IReadOnlyList<DefinitionSummary>>>> ListedLinksAsync(
        DefinitionTypeSpec spec, Guid[] ids, CancellationToken ct)
    {
        string[] names = [.. spec.Links.Where(l => l.InLists).Select(l => l.Name)];
        List<DefinitionLink> rows = names.Length == 0 ? []
            : await db.Set<DefinitionLink>().AsNoTracking().Where(l => ids.Contains(l.SourceId) && names.Contains(l.Name)).ToListAsync(ct);
        var targets = (await directory.GetManyAsync(rows.Select(l => l.TargetId), ct)).ToDictionary(t => t.Id);
        ILookup<(Guid, string), DefinitionSummary> links = rows.Where(l => targets.ContainsKey(l.TargetId))
            .ToLookup(l => (l.SourceId, l.Name), l => targets[l.TargetId]);
        return id => names.ToDictionary(n => n, n => (IReadOnlyList<DefinitionSummary>)[.. links[(id, n)].OrderBy(t => t.Code, StringComparer.Ordinal)], StringComparer.Ordinal);
    }

    /// <summary>Replaces the given link sets and the reference-attribute index rows, updating the audited mirror of
    /// every owner touched. Returns whether this definition's own links changed.</summary>
    private async Task<bool> ApplyLinksAsync(DefinitionTypeSpec spec, ReferenceDefinition definition, Prepared prepared, CancellationToken ct)
    {
        DbSet<DefinitionLink> set = db.Set<DefinitionLink>();
        List<DefinitionLink> owned = [.. prepared.Rows.Where(l => l.SourceId == definition.Id)];
        bool changed = false;

        foreach ((string name, IReadOnlyList<Guid> targets) in prepared.Links)
        {
            LinkSpec link = spec.Link(name)!;
            if (link.InverseOf is { } inverse)
            {
                DefinitionLink[] incoming =
                    [.. prepared.Rows.Where(l => l.TargetId == definition.Id && l.SourceType == inverse.SourceType && l.Name == inverse.Name)];
                HashSet<Guid> wanted = [.. targets];
                List<Guid> touched = [];
                foreach (DefinitionLink row in incoming.Where(r => !wanted.Contains(r.SourceId)))
                {
                    set.Remove(row);
                    touched.Add(row.SourceId);
                }

                foreach (Guid source in wanted.Where(w => incoming.All(r => r.SourceId != w)))
                {
                    set.Add(DefinitionLink.Create(source, inverse.SourceType, inverse.Name, definition.Id, spec.Key));
                    touched.Add(source);
                }

                if (touched.Count > 0)
                {
                    changed = true;
                    await db.SaveChangesAsync(ct);
                    foreach (ReferenceDefinition owner in await All.Where(d => touched.Contains(d.Id)).ToListAsync(ct))
                    {
                        List<DefinitionLink> links = await set.AsNoTracking().Where(l => l.SourceId == owner.Id).ToListAsync(ct);
                        if (owner.SetLinks(MirrorOf(links)))
                        {
                            ClearReviewAfterEdit(owner);
                        }
                    }
                }

                continue;
            }

            var existing = owned.Where(l => l.Name == name).ToList();
            HashSet<Guid> keep = [.. targets];
            foreach (DefinitionLink row in existing.Where(r => !keep.Contains(r.TargetId)))
            {
                set.Remove(row);
                owned.Remove(row);
                changed = true;
            }

            foreach (Guid target in keep.Where(t => existing.All(r => r.TargetId != t)))
            {
                var row = DefinitionLink.Create(definition.Id, spec.Key, name, target, link.TargetType);
                set.Add(row);
                owned.Add(row);
                changed = true;
            }
        }

        // Reference attributes, indexed so usage and deletes see them.
        foreach (AttributeSpec attribute in spec.Attributes.Where(a => a.Kind == AttributeKind.Reference))
        {
            string name = DefinitionLinks.AttributePrefix + attribute.Name;
            DefinitionLink? row = owned.FirstOrDefault(l => l.Name == name);
            Guid? target = prepared.Attributes.References.TryGetValue(attribute.Name, out Guid t) ? t : null;
            if (row is not null && row.TargetId != target)
            {
                set.Remove(row);
            }

            if (target is { } add && row?.TargetId != add)
            {
                set.Add(DefinitionLink.Create(definition.Id, spec.Key, name, add, attribute.TargetType!));
            }
        }

        if (prepared.Links.Keys.Any(k => !spec.Link(k)!.IsInverse))
        {
            changed |= definition.SetLinks(MirrorOf(owned));
        }

        return changed;
    }

    /// <summary>The audited JSON mirror of a definition's owned link sets: <c>{ "domains": [ids…] }</c>, sorted.</summary>
    private static string MirrorOf(IEnumerable<DefinitionLink> owned)
    {
        JsonObject mirror = [];
        foreach (IGrouping<string, DefinitionLink> set in owned.Where(l => !l.Name.StartsWith(DefinitionLinks.AttributePrefix, StringComparison.Ordinal))
                     .GroupBy(l => l.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            mirror[set.Key] = new JsonArray([.. set.Select(l => l.TargetId).Order().Select(g => (JsonNode)JsonValue.Create(g.ToString()))]);
        }

        return mirror.ToJsonString();
    }

    private static string RevisionContent(ReferenceDefinition d) => new JsonObject
    {
        ["code"] = d.Code,
        ["nameAr"] = d.NameAr,
        ["nameEn"] = d.NameEn,
        ["descriptionAr"] = d.DescriptionAr,
        ["descriptionEn"] = d.DescriptionEn,
        ["parentId"] = d.ParentId?.ToString(),
        ["attributes"] = DefinitionAttributes.Parse(d.Attributes),
        ["links"] = JsonNode.Parse(d.Links),
    }.ToJsonString();

    private async Task<IReadOnlyList<UsageCount>> CountUsageAsync(DefinitionTypeSpec spec, Guid id, CancellationToken ct)
    {
        List<UsageCount> all = [];
        foreach (IDefinitionUsageProvider provider in usageProviders)
        {
            all.AddRange(await provider.CountAsync(id, spec.Key, ct));
        }

        return [.. all.Where(u => u.Count > 0).GroupBy(u => u.Kind).Select(g => new UsageCount(g.Key, g.Sum(u => u.Count))).OrderBy(u => u.Kind, StringComparer.Ordinal)];
    }

    private async Task<DefinitionDetails> DetailsAsync(DefinitionTypeSpec spec, ReferenceDefinition d, CancellationToken ct)
    {
        List<DefinitionSummary> ancestors = [];
        Guid? up = d.ParentId;
        for (int guard = 0; up is { } next && guard < 16; guard++)
        {
            if (await All.AsNoTracking().FirstOrDefaultAsync(x => x.Id == next, ct) is not { } parent)
            {
                break;
            }

            ancestors.Insert(0, parent.ToSummary(true));
            up = parent.ParentId;
        }

        bool effective = d.IsActive && ancestors.All(a => a.IsActive);
        ancestors = [.. ancestors.Select((a, i) => a with { IsEffectivelyActive = ancestors.Take(i + 1).All(x => x.IsActive) })];

        JsonObject attributes = DefinitionAttributes.Parse(d.Attributes);
        var referenceIds = spec.Attributes.Where(a => a.Kind == AttributeKind.Reference && attributes[a.Name] is not null)
            .ToDictionary(a => a.Name, a => Guid.Parse(attributes[a.Name]!.GetValue<string>()), StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<Guid>> links = LinkSets(spec, d.Id, await LinkRows(spec, d.Id).AsNoTracking().ToListAsync(ct));
        IReadOnlyList<DefinitionSummary> targets = await directory.GetManyAsync(referenceIds.Values.Concat(links.Values.SelectMany(v => v)), ct);
        var byId = targets.ToDictionary(t => t.Id);

        UserDisplayName? reviewer = d.ReviewedBy is { } rb ? (await userNames.GetNamesAsync([rb], ct)).GetValueOrDefault(rb) : null;
        return new DefinitionDetails(
            d.Id, d.Type, d.Code, d.NameAr, d.NameEn, d.DescriptionAr, d.DescriptionEn, d.ParentId, ancestors, d.Sequence,
            d.IsActive, effective, JsonElement.Parse(d.Attributes),
            referenceIds.ToDictionary(r => r.Key, r => (IReadOnlyList<DefinitionSummary>)(byId.TryGetValue(r.Value, out DefinitionSummary? s) ? [s] : []), StringComparer.Ordinal),
            links.ToDictionary(l => l.Key, l => (IReadOnlyList<DefinitionSummary>)[.. l.Value.Where(byId.ContainsKey).Select(id => byId[id]).OrderBy(s => s.Code, StringComparer.Ordinal)], StringComparer.Ordinal),
            d.ReviewedAt, d.ReviewedBy, reviewer?.Name, reviewer?.NameEn, d.Revision, d.CreatedAt, d.CreatedBy, d.Version) { Warnings = await WarningsAsync(d, ct) };
    }

    private async Task<IReadOnlyList<string>> WarningsAsync(ReferenceDefinition d, CancellationToken ct)
    {
        List<string> found = [];
        foreach (IDefinitionWarnings source in warnings)
        {
            found.AddRange(await source.FindAsync(d.Id, d.Type, ct));
        }

        return found;
    }

    private static IQueryable<ReferenceDefinition> Sort(IQueryable<ReferenceDefinition> rows, string? sort, DefinitionTypeSpec spec)
    {
        bool descending = sort?.StartsWith('-') == true;
        string key = (sort ?? (spec.Ordered ? "sequence" : "code")).TrimStart('-');
        return (key, descending) switch
        {
            ("nameAr", false) => rows.OrderBy(d => d.NameAr).ThenBy(d => d.Code),
            ("nameAr", true) => rows.OrderByDescending(d => d.NameAr).ThenBy(d => d.Code),
            ("nameEn", false) => rows.OrderBy(d => d.NameEn).ThenBy(d => d.Code),
            ("nameEn", true) => rows.OrderByDescending(d => d.NameEn).ThenBy(d => d.Code),
            ("sequence", false) => rows.OrderBy(d => d.ParentId).ThenBy(d => d.Sequence).ThenBy(d => d.Code),
            ("sequence", true) => rows.OrderBy(d => d.ParentId).ThenByDescending(d => d.Sequence).ThenBy(d => d.Code),
            ("createdAt", false) => rows.OrderBy(d => d.CreatedAt).ThenBy(d => d.Id),
            ("createdAt", true) => rows.OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id),
            (_, true) => rows.OrderByDescending(d => d.Code),
            _ => rows.OrderBy(d => d.Code),
        };
    }

    private static string? FilterJson(AttributeSpec attribute, string value)
    {
        JsonNode? node = attribute.Kind switch
        {
            AttributeKind.Enum => attribute.Values.FirstOrDefault(v => v.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } v ? JsonValue.Create(v) : null,
            AttributeKind.EnumSet => attribute.Values.FirstOrDefault(v => v.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } v ? new JsonArray(JsonValue.Create(v)) : null,
            AttributeKind.Reference => Guid.TryParse(value, out Guid g) ? JsonValue.Create(g.ToString()) : null,
            AttributeKind.Boolean => bool.TryParse(value, out bool b) ? JsonValue.Create(b) : null,
            AttributeKind.WholeNumber => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l) ? JsonValue.Create(l) : null,
            AttributeKind.Text => JsonValue.Create(value),
            _ => null,
        };
        return node is null ? null : new JsonObject { [attribute.Name] = node }.ToJsonString();
    }

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
