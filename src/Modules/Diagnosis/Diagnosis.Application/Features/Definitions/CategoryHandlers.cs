using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using Diagnosis.Contracts.Definitions;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Definitions;

/// <summary>Diagnosis categories (plan A2): a tree at most three levels deep, ordered within a parent.</summary>
internal sealed class CategoryReads(DiagnosisDbContext db)
{
    public async Task<CategoryItem> ItemAsync(DiagnosisCategory c, CancellationToken ct) =>
        Map(c, await db.Diagnoses.CountAsync(d => d.CategoryId == c.Id, ct));

    public static CategoryItem Map(DiagnosisCategory c, int count) =>
        new(c.Id, c.Code, c.NameAr, c.NameEn, c.DescriptionAr, c.DescriptionEn, c.ParentId, c.Sequence, c.IsActive, c.ReviewedAt, count, c.Version);

    /// <summary>The depth the category would have under <paramref name="parentId"/> (1 for a root), or null when the
    /// parent is unknown or is the category itself or one of its descendants.</summary>
    public async Task<int?> DepthUnderAsync(Guid? parentId, Guid? self, CancellationToken ct)
    {
        Dictionary<Guid, Guid?> parents = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.ParentId, ct);
        int depth = 1;
        Guid? current = parentId;
        while (current is { } id)
        {
            if (id == self || !parents.TryGetValue(id, out Guid? next) || depth > 10)
            {
                return null;
            }

            depth++;
            current = next;
        }

        if (self is { } me)
        {
            // The deepest branch below the category moves with it.
            depth += SubtreeHeight(me, parents) - 1;
        }

        return depth;
    }

    private static int SubtreeHeight(Guid id, Dictionary<Guid, Guid?> parents)
    {
        int best = 1;
        foreach (Guid child in parents.Where(p => p.Value == id).Select(p => p.Key))
        {
            best = Math.Max(best, 1 + SubtreeHeight(child, parents));
        }

        return best;
    }
}

internal sealed class ListCategoriesHandler(DiagnosisDbContext db) : IQueryHandler<ListCategoriesQuery, IReadOnlyList<CategoryItem>>
{
    public async Task<Result<IReadOnlyList<CategoryItem>>> HandleAsync(ListCategoriesQuery query, CancellationToken ct = default)
    {
        Dictionary<Guid, int> counts = await db.Diagnoses.GroupBy(d => d.CategoryId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        List<DiagnosisCategory> rows = await db.Categories.AsNoTracking().Where(c => query.IncludeInactive || c.IsActive)
            .OrderBy(c => c.ParentId).ThenBy(c => c.Sequence).ThenBy(c => c.Code).ToListAsync(ct);
        return rows.Select(c => CategoryReads.Map(c, counts.GetValueOrDefault(c.Id))).ToList();
    }
}

internal sealed class CreateCategoryHandler(DiagnosisDbContext db, CategoryReads reads, TimeProvider clock) : ICommandHandler<CreateCategoryCommand, CategoryItem>
{
    public async Task<Result<CategoryItem>> HandleAsync(CreateCategoryCommand command, CancellationToken ct = default)
    {
        CategoryInput input = command.Input;
        string code = input.Code.Trim().ToUpperInvariant();
        if (await db.Categories.AnyAsync(c => c.Code == code, ct))
        {
            return DiagnosisErrors.CategoryCodeTaken;
        }

        if (await reads.DepthUnderAsync(input.ParentId, null, ct) is not { } depth)
        {
            return DiagnosisErrors.CategoryParentInvalid;
        }

        if (depth > DiagnosisCategory.MaxDepth)
        {
            return DiagnosisErrors.CategoryTooDeep;
        }

        int sequence = (await db.Categories.Where(c => c.ParentId == input.ParentId).MaxAsync(c => (int?)c.Sequence, ct) ?? 0) + 1;
        var category = DiagnosisCategory.Create(null, code, clock.GetUtcNow());
        category.Set(input.NameAr, input.NameEn, input.DescriptionAr, input.DescriptionEn, input.ParentId, sequence);
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(category, ct);
    }
}

internal sealed class UpdateCategoryHandler(DiagnosisDbContext db, CategoryReads reads) : ICommandHandler<UpdateCategoryCommand, CategoryItem>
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

        CategoryInput input = command.Input;
        if (!string.IsNullOrWhiteSpace(input.Code) && input.Code.Trim().ToUpperInvariant() != category.Code)
        {
            return DiagnosisErrors.CodeImmutable;
        }

        if (input.ParentId != category.ParentId)
        {
            if (await reads.DepthUnderAsync(input.ParentId, category.Id, ct) is not { } depth)
            {
                return DiagnosisErrors.CategoryParentInvalid;
            }

            if (depth > DiagnosisCategory.MaxDepth)
            {
                return DiagnosisErrors.CategoryTooDeep;
            }
        }

        int sequence = input.ParentId == category.ParentId
            ? category.Sequence
            : (await db.Categories.Where(c => c.ParentId == input.ParentId).MaxAsync(c => (int?)c.Sequence, ct) ?? 0) + 1;
        category.Set(input.NameAr, input.NameEn, input.DescriptionAr, input.DescriptionEn, input.ParentId, sequence);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(category, ct);
    }
}

internal sealed class SetCategoryStatusHandler(DiagnosisDbContext db, CategoryReads reads) : ICommandHandler<SetCategoryStatusCommand, CategoryItem>
{
    public async Task<Result<CategoryItem>> HandleAsync(SetCategoryStatusCommand command, CancellationToken ct = default)
    {
        if (await db.Categories.SingleOrDefaultAsync(c => c.Id == command.Id, ct) is not { } category)
        {
            return DiagnosisErrors.CategoryNotFound;
        }

        category.SetActive(command.Active);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(category, ct);
    }
}

internal sealed class ReviewCategoryHandler(DiagnosisDbContext db, CategoryReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<ReviewCategoryCommand, CategoryItem>
{
    public async Task<Result<CategoryItem>> HandleAsync(ReviewCategoryCommand command, CancellationToken ct = default)
    {
        if (await db.Categories.SingleOrDefaultAsync(c => c.Id == command.Id, ct) is not { } category)
        {
            return DiagnosisErrors.CategoryNotFound;
        }

        category.Review(access.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(category, ct);
    }
}

internal sealed class DeleteCategoryHandler(DiagnosisDbContext db) : ICommandHandler<DeleteCategoryCommand>
{
    public async Task<Result> HandleAsync(DeleteCategoryCommand command, CancellationToken ct = default)
    {
        if (await db.Categories.SingleOrDefaultAsync(c => c.Id == command.Id, ct) is not { } category)
        {
            return DiagnosisErrors.CategoryNotFound;
        }

        if (await db.Categories.AnyAsync(c => c.ParentId == category.Id, ct) || await db.Diagnoses.AnyAsync(d => d.CategoryId == category.Id, ct))
        {
            return DiagnosisErrors.CategoryInUse;
        }

        db.Categories.Remove(category);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ReorderCategoriesHandler(DiagnosisDbContext db) : ICommandHandler<ReorderCategoriesCommand>
{
    public async Task<Result> HandleAsync(ReorderCategoriesCommand command, CancellationToken ct = default)
    {
        List<DiagnosisCategory> siblings = await db.Categories.Where(c => c.ParentId == command.ParentId).ToListAsync(ct);
        if (siblings.Count != command.OrderedIds.Count || siblings.Any(s => !command.OrderedIds.Contains(s.Id)))
        {
            return DiagnosisErrors.CategoryParentInvalid;
        }

        for (int i = 0; i < command.OrderedIds.Count; i++)
        {
            siblings.Single(s => s.Id == command.OrderedIds[i]).SetSequence(i + 1);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
