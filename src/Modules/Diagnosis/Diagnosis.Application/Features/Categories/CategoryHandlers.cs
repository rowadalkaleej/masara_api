using System.Text.RegularExpressions;
using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Definitions;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Categories;

/// <summary>Reads and tree helpers for diagnosis categories (C1: three levels at most).</summary>
internal sealed partial class CategoryReads(DiagnosisDbContext db)
{
    [GeneratedRegex("^[A-Z0-9-]{1,30}$")]
    public static partial Regex CodePattern();

    public async Task<CategoryItem> ItemAsync(Guid id, CancellationToken ct)
    {
        DiagnosisCategory c = await db.Categories.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        int children = await db.Categories.CountAsync(x => x.ParentId == id, ct);
        int diagnoses = await db.Diagnoses.CountAsync(d => d.CategoryId == id, ct);
        return Map(c, children, diagnoses);
    }

    public static CategoryItem Map(DiagnosisCategory c, int children, int diagnoses) =>
        new(c.Id, c.ParentId, c.Level, c.Code, c.NameAr, c.NameEn, c.DescriptionAr, c.DescriptionEn, c.Sequence, c.IsActive, children, diagnoses,
            c.CreatedAt, c.UpdatedAt, c.Version);

    /// <summary>The next sequence among the children of <paramref name="parentId"/>.</summary>
    public async Task<int> NextSequenceAsync(Guid? parentId, CancellationToken ct) =>
        (await db.Categories.Where(c => c.ParentId == parentId).MaxAsync(c => (int?)c.Sequence, ct) ?? 0) + 1;

    /// <summary>True when a sibling under <paramref name="parentId"/> (other than <paramref name="self"/>) has one of the names.</summary>
    public Task<bool> NameTakenAsync(Guid? parentId, Guid? self, string nameAr, string nameEn, CancellationToken ct)
    {
        string ar = nameAr.Trim();
        string en = nameEn.Trim();
        return db.Categories.AnyAsync(c => c.ParentId == parentId && c.Id != self && (c.NameAr == ar || c.NameEn == en), ct);
    }

    /// <summary>Every category id below <paramref name="id"/>, with its depth below it (1 = child).</summary>
    public static Dictionary<Guid, int> Descendants(Guid id, IReadOnlyCollection<DiagnosisCategory> all)
    {
        Dictionary<Guid, int> found = [];
        Queue<(Guid Id, int Depth)> queue = new([(id, 0)]);
        while (queue.Count > 0)
        {
            (Guid current, int depth) = queue.Dequeue();
            foreach (DiagnosisCategory child in all.Where(c => c.ParentId == current))
            {
                if (found.TryAdd(child.Id, depth + 1))
                {
                    queue.Enqueue((child.Id, depth + 1));
                }
            }
        }

        return found;
    }

    /// <summary>A picker row of a diagnosis; <paramref name="byId"/> holds every category.</summary>
    public static DiagnosisLookupItem LookupItem(DiagnosisDefinition d, IReadOnlyDictionary<Guid, DiagnosisCategory> byId) =>
        new(d.Id, d.Code, d.NameAr, d.NameEn, d.Abbreviation, d.Status.ToString(), d.CategoryId, byId[d.CategoryId].NameAr, byId[d.CategoryId].NameEn,
            DiagnosisDefinitions.Diagnosis, d.CategoryId, d.Sequence, d.Status == DiagnosisStatus.Active,
            d.Status == DiagnosisStatus.Active && EffectivelyActive(d.CategoryId, byId));

    /// <summary>True when the category and every parent above it are active.</summary>
    public static bool EffectivelyActive(Guid? id, IReadOnlyDictionary<Guid, DiagnosisCategory> byId)
    {
        for (int guard = 0; id is { } current && guard < 10; guard++)
        {
            if (!byId.TryGetValue(current, out DiagnosisCategory? c) || !c.IsActive)
            {
                return false;
            }

            id = c.ParentId;
        }

        return true;
    }
}

internal sealed class GetCategoryTreeHandler(DiagnosisDbContext db) : IQueryHandler<GetCategoryTreeQuery, IReadOnlyList<CategoryNode>>
{
    public async Task<Result<IReadOnlyList<CategoryNode>>> HandleAsync(GetCategoryTreeQuery query, CancellationToken ct = default)
    {
        List<DiagnosisCategory> all = await db.Categories.AsNoTracking().ToListAsync(ct);
        Dictionary<Guid, int> counts = await db.Diagnoses.GroupBy(d => d.CategoryId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        ILookup<Guid, DiagnosisLookupItem> diagnoses = Enumerable.Empty<DiagnosisLookupItem>().ToLookup(d => d.CategoryId);
        if (query.IncludeDiagnoses)
        {
            var byId = all.ToDictionary(c => c.Id);
            diagnoses = (await db.Diagnoses.AsNoTracking().IgnoreAutoIncludes()
                    .Where(d => query.IncludeInactive || d.Status == DiagnosisStatus.Active)
                    .OrderBy(d => d.Sequence).ThenBy(d => d.Code).ToListAsync(ct))
                .Select(d => CategoryReads.LookupItem(d, byId))
                .ToLookup(d => d.CategoryId);
        }

        ILookup<Guid?, DiagnosisCategory> children = all.Where(c => query.IncludeInactive || c.IsActive)
            .OrderBy(c => c.Sequence).ThenBy(c => c.Code).ToLookup(c => c.ParentId);

        List<CategoryNode> Build(Guid? parentId) =>
        [
            .. children[parentId].Select(c => new CategoryNode(
                c.Id, c.ParentId, c.Level, c.Code, c.NameAr, c.NameEn, c.Sequence, c.IsActive, counts.GetValueOrDefault(c.Id), Build(c.Id),
                [.. diagnoses[c.Id]])),
        ];

        return Build(null);
    }
}

internal sealed class ListCategoriesHandler(DiagnosisDbContext db) : IQueryHandler<ListCategoriesQuery, PageResponse<CategoryItem>>
{
    public async Task<Result<PageResponse<CategoryItem>>> HandleAsync(ListCategoriesQuery query, CancellationToken ct = default)
    {
        IQueryable<DiagnosisCategory> rows = db.Categories.AsNoTracking();
        if (Like.Contains(query.Search) is { } pattern)
        {
            rows = rows.Where(c => EF.Functions.ILike(c.Code, pattern, Like.EscapeCharacter) || EF.Functions.ILike(c.NameAr, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(c.NameEn, pattern, Like.EscapeCharacter));
        }

        if (query.ParentId is { } parentId)
        {
            rows = rows.Where(c => c.ParentId == parentId);
        }

        if (query.Level is { } level)
        {
            rows = rows.Where(c => c.Level == level);
        }

        if (query.Active is { } active)
        {
            rows = rows.Where(c => c.IsActive == active);
        }

        (int page, int pageSize) = PageResponse<CategoryItem>.Normalize(query.Page, query.PageSize);
        int total = await rows.CountAsync(ct);
        if (!PageWindow.TrySkip(page, pageSize, out int skip))
        {
            return PageResponse<CategoryItem>.Empty(page, pageSize, total);
        }

        List<DiagnosisCategory> items = await rows.OrderBy(c => c.Level).ThenBy(c => c.Sequence).ThenBy(c => c.Code).Skip(skip).Take(pageSize).ToListAsync(ct);
        Guid[] ids = [.. items.Select(i => i.Id)];
        Dictionary<Guid, int> children = await db.Categories.Where(c => c.ParentId != null && ids.Contains(c.ParentId.Value)).GroupBy(c => c.ParentId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        Dictionary<Guid, int> diagnoses = await db.Diagnoses.Where(d => ids.Contains(d.CategoryId)).GroupBy(d => d.CategoryId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return new PageResponse<CategoryItem>(
            [.. items.Select(c => CategoryReads.Map(c, children.GetValueOrDefault(c.Id), diagnoses.GetValueOrDefault(c.Id)))], page, pageSize, total);
    }
}

internal sealed class GetCategoryHandler(DiagnosisDbContext db, CategoryReads reads) : IQueryHandler<GetCategoryQuery, CategoryItem>
{
    public async Task<Result<CategoryItem>> HandleAsync(GetCategoryQuery query, CancellationToken ct = default) =>
        await db.Categories.AnyAsync(c => c.Id == query.Id, ct) ? await reads.ItemAsync(query.Id, ct) : DiagnosisErrors.CategoryNotFound;
}

internal sealed class LookupCategoriesHandler(DiagnosisDbContext db) : IQueryHandler<LookupCategoriesQuery, IReadOnlyList<DefinitionSummary>>
{
    public const int MaxLimit = 200;

    public async Task<Result<IReadOnlyList<DefinitionSummary>>> HandleAsync(LookupCategoriesQuery query, CancellationToken ct = default)
    {
        // The tree is small (tens of rows): filter in memory so "effectively active" follows the parents.
        List<DiagnosisCategory> all = await db.Categories.AsNoTracking().ToListAsync(ct);
        var byId = all.ToDictionary(c => c.Id);
        IEnumerable<DiagnosisCategory> rows = all;
        if (query.Ids is { Count: > 0 })
        {
            // Resolving chosen ids shows them whatever their status (a picker shows what is already saved).
            HashSet<Guid> wanted = [.. query.Ids.Take(MaxLimit)];
            rows = rows.Where(c => wanted.Contains(c.Id));
        }
        else if (!query.IncludeInactive)
        {
            rows = rows.Where(c => CategoryReads.EffectivelyActive(c.Id, byId));
        }

        if (query.ParentId is { } parentId)
        {
            rows = rows.Where(c => c.ParentId == parentId);
        }

        if (query.AncestorId is { } ancestorId)
        {
            Dictionary<Guid, int> scope = CategoryReads.Descendants(ancestorId, all);
            rows = rows.Where(c => scope.ContainsKey(c.Id));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string term = query.Search.Trim();
            rows = rows.Where(c => c.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || c.NameAr.Contains(term, StringComparison.OrdinalIgnoreCase) || c.NameEn.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return rows.OrderBy(c => c.Level).ThenBy(c => c.Sequence).Take(Math.Clamp(query.Limit, 1, MaxLimit))
            .Select(c => new DefinitionSummary(c.Id, DiagnosisDefinitions.Category, c.Code, c.NameAr, c.NameEn, c.ParentId, c.Sequence, c.IsActive,
                CategoryReads.EffectivelyActive(c.Id, byId)))
            .ToList();
    }
}

internal sealed class GetCategoryUsageHandler(DiagnosisDbContext db, DefinitionUsage usage) : IQueryHandler<GetCategoryUsageQuery, IReadOnlyList<UsageItem>>
{
    public async Task<Result<IReadOnlyList<UsageItem>>> HandleAsync(GetCategoryUsageQuery query, CancellationToken ct = default) =>
        await db.Categories.AnyAsync(c => c.Id == query.Id, ct)
            ? Result.Success(await usage.OfCategoryAsync(query.Id, ct))
            : DiagnosisErrors.CategoryNotFound;
}

internal sealed class CreateCategoryValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryValidator()
    {
        RuleFor(c => c.Code).NotEmpty().Must(code => CategoryReads.CodePattern().IsMatch(DiagnosisCategory.NormalizeCode(code ?? string.Empty)))
            .WithErrorCode("diagnosis.categories.code_invalid").WithMessage("Use 1 to 30 letters, digits or dashes.");
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(DiagnosisCategory.NameMaxLength);
        RuleFor(c => c.NameEn).NotEmpty().MaximumLength(DiagnosisCategory.NameMaxLength);
        RuleFor(c => c.DescriptionAr).MaximumLength(DiagnosisCategory.DescriptionMaxLength);
        RuleFor(c => c.DescriptionEn).MaximumLength(DiagnosisCategory.DescriptionMaxLength);
    }
}

internal sealed class UpdateCategoryValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(DiagnosisCategory.NameMaxLength);
        RuleFor(c => c.NameEn).NotEmpty().MaximumLength(DiagnosisCategory.NameMaxLength);
        RuleFor(c => c.DescriptionAr).MaximumLength(DiagnosisCategory.DescriptionMaxLength);
        RuleFor(c => c.DescriptionEn).MaximumLength(DiagnosisCategory.DescriptionMaxLength);
    }
}

internal sealed class CreateCategoryHandler(DiagnosisDbContext db, CategoryReads reads, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateCategoryCommand, CategoryItem>
{
    public async Task<Result<CategoryItem>> HandleAsync(CreateCategoryCommand command, CancellationToken ct = default)
    {
        string code = DiagnosisCategory.NormalizeCode(command.Code);
        if (await db.Categories.AnyAsync(c => c.Code == code, ct))
        {
            return DiagnosisErrors.CategoryCodeTaken;
        }

        DiagnosisCategory? parent = null;
        if (command.ParentId is { } parentId)
        {
            parent = await db.Categories.SingleOrDefaultAsync(c => c.Id == parentId, ct);
            if (parent is null)
            {
                return DiagnosisErrors.CategoryParentNotFound;
            }

            if (!parent.IsActive)
            {
                return DiagnosisErrors.CategoryParentInactive;
            }
        }

        if (await reads.NameTakenAsync(command.ParentId, null, command.NameAr, command.NameEn, ct))
        {
            return DiagnosisErrors.CategoryNameTaken;
        }

        Result<DiagnosisCategory> created = DiagnosisCategory.Create(
            null, code, command.NameAr, command.NameEn, command.DescriptionAr, command.DescriptionEn, parent, await reads.NextSequenceAsync(command.ParentId, ct),
            clock.GetUtcNow(), user.UserId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Categories.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(created.Value!.Id, ct);
    }
}

internal sealed class UpdateCategoryHandler(DiagnosisDbContext db, CategoryReads reads, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<UpdateCategoryCommand, CategoryItem>
{
    public async Task<Result<CategoryItem>> HandleAsync(UpdateCategoryCommand command, CancellationToken ct = default)
    {
        if (await db.Categories.SingleOrDefaultAsync(c => c.Id == command.Id, ct) is not { } category)
        {
            return DiagnosisErrors.CategoryNotFound;
        }

        if (command.ExpectedVersion is { } v && v != category.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (await reads.NameTakenAsync(category.ParentId, category.Id, command.NameAr, command.NameEn, ct))
        {
            return DiagnosisErrors.CategoryNameTaken;
        }

        category.Rename(command.NameAr, command.NameEn, command.DescriptionAr, command.DescriptionEn, clock.GetUtcNow(), user.UserId);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(category.Id, ct);
    }
}

internal sealed class MoveCategoryHandler(DiagnosisDbContext db, CategoryReads reads, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<MoveCategoryCommand, CategoryItem>
{
    public async Task<Result<CategoryItem>> HandleAsync(MoveCategoryCommand command, CancellationToken ct = default)
    {
        List<DiagnosisCategory> all = await db.Categories.ToListAsync(ct);
        if (all.FirstOrDefault(c => c.Id == command.Id) is not { } category)
        {
            return DiagnosisErrors.CategoryNotFound;
        }

        if (command.ExpectedVersion is { } v && v != category.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (command.ParentId == category.ParentId)
        {
            return await reads.ItemAsync(category.Id, ct);
        }

        DiagnosisCategory? parent = null;
        if (command.ParentId is { } parentId)
        {
            parent = all.FirstOrDefault(c => c.Id == parentId);
            if (parent is null)
            {
                return DiagnosisErrors.CategoryParentNotFound;
            }

            if (!parent.IsActive)
            {
                return DiagnosisErrors.CategoryParentInactive;
            }
        }

        Dictionary<Guid, int> below = CategoryReads.Descendants(category.Id, all);
        int height = below.Count == 0 ? 1 : below.Values.Max() + 1;
        if (await reads.NameTakenAsync(command.ParentId, category.Id, category.NameAr, category.NameEn, ct))
        {
            return DiagnosisErrors.CategoryNameTaken;
        }

        Guid? oldParent = category.ParentId;
        Result moved = category.Move(parent, parent is not null && below.ContainsKey(parent.Id), height, await reads.NextSequenceAsync(command.ParentId, ct),
            clock.GetUtcNow(), user.UserId);
        if (moved.IsFailure)
        {
            return moved.Error;
        }

        // The sub-tree keeps its shape below the moved category.
        foreach ((Guid id, int depth) in below)
        {
            all.Single(c => c.Id == id).SetLevel(category.Level + depth);
        }

        // Close the gap the category left among its old siblings.
        int sequence = 1;
        foreach (DiagnosisCategory sibling in all.Where(c => c.ParentId == oldParent && c.Id != category.Id).OrderBy(c => c.Sequence))
        {
            sibling.SetSequence(sequence++);
        }

        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(category.Id, ct);
    }
}

internal sealed class SetCategoryStatusHandler(DiagnosisDbContext db, CategoryReads reads, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<SetCategoryStatusCommand, CategoryItem>
{
    public async Task<Result<CategoryItem>> HandleAsync(SetCategoryStatusCommand command, CancellationToken ct = default)
    {
        if (await db.Categories.SingleOrDefaultAsync(c => c.Id == command.Id, ct) is not { } category)
        {
            return DiagnosisErrors.CategoryNotFound;
        }

        if (command.Active && category.ParentId is { } parentId && !await db.Categories.AnyAsync(c => c.Id == parentId && c.IsActive, ct))
        {
            return DiagnosisErrors.CategoryParentInactive;
        }

        category.SetActive(command.Active, clock.GetUtcNow(), user.UserId);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(category.Id, ct);
    }
}

internal sealed class ReorderCategoriesHandler(DiagnosisDbContext db) : ICommandHandler<ReorderCategoriesCommand>
{
    public async Task<Result> HandleAsync(ReorderCategoriesCommand command, CancellationToken ct = default)
    {
        List<DiagnosisCategory> siblings = await db.Categories.Where(c => c.ParentId == command.ParentId).ToListAsync(ct);
        if (siblings.Count != command.Ids.Count || command.Ids.Distinct().Count() != command.Ids.Count || siblings.Any(s => !command.Ids.Contains(s.Id)))
        {
            return DiagnosisErrors.CategoryOrderInvalid;
        }

        for (int i = 0; i < command.Ids.Count; i++)
        {
            siblings.Single(s => s.Id == command.Ids[i]).SetSequence(i + 1);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class DeleteCategoryHandler(DiagnosisDbContext db, DefinitionUsage usage) : ICommandHandler<DeleteCategoryCommand>
{
    public async Task<Result> HandleAsync(DeleteCategoryCommand command, CancellationToken ct = default)
    {
        if (await db.Categories.SingleOrDefaultAsync(c => c.Id == command.Id, ct) is not { } category)
        {
            return DiagnosisErrors.CategoryNotFound;
        }

        IReadOnlyList<UsageItem> used = await usage.OfCategoryAsync(category.Id, ct);
        if (used.Count > 0)
        {
            return DiagnosisErrors.CategoryInUse.WithExtension("usage", used);
        }

        db.Categories.Remove(category);
        await db.SaveChangesAsync(ct);

        // Close the gap among the remaining siblings.
        int sequence = 1;
        foreach (DiagnosisCategory sibling in await db.Categories.Where(c => c.ParentId == category.ParentId).OrderBy(c => c.Sequence).ToListAsync(ct))
        {
            sibling.SetSequence(sequence++);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
