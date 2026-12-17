using SharedKernel;

namespace Diagnosis.Domain.Definitions;

/// <summary>A diagnosis category (C1): a tree at most three levels deep, ordered among siblings, Active or Inactive
/// (O8). Its code never changes.</summary>
internal sealed class DiagnosisCategory : IAuditable
{
    public const int MaxLevel = 3;
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;

    private DiagnosisCategory()
    {
    }

    public Guid Id { get; private set; }
    public Guid? ParentId { get; private set; }

    /// <summary>1 for a top category, parent's level + 1 below it.</summary>
    public int Level { get; private set; }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public int Sequence { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>, the <c>If-Match</c> token.</summary>
    public uint Version { get; private set; }

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    /// <summary>A new category under <paramref name="parent"/> (or at the top). Refuses a fourth level.</summary>
    public static Result<DiagnosisCategory> Create(
        Guid? id, string code, string nameAr, string nameEn, string? descriptionAr, string? descriptionEn, DiagnosisCategory? parent, int sequence,
        DateTimeOffset now, Guid? by)
    {
        int level = parent is null ? 1 : parent.Level + 1;
        if (level > MaxLevel)
        {
            return DiagnosisErrors.CategoryTooDeep;
        }

        var category = new DiagnosisCategory
        {
            Id = id ?? Guid.CreateVersion7(),
            Code = NormalizeCode(code),
            ParentId = parent?.Id,
            Level = level,
            Sequence = sequence,
            IsActive = true,
            CreatedAt = now,
            CreatedBy = by,
        };
        category.SetNames(nameAr, nameEn, descriptionAr, descriptionEn);
        return category;
    }

    public void Rename(string nameAr, string nameEn, string? descriptionAr, string? descriptionEn, DateTimeOffset now, Guid? by)
    {
        SetNames(nameAr, nameEn, descriptionAr, descriptionEn);
        Touch(now, by);
    }

    /// <summary>Moves the category under <paramref name="parent"/> (null = top). <paramref name="subtreeHeight"/> is 1
    /// for a category without sub-categories, 2 with children, 3 with grandchildren; the deepest one must stay within
    /// three levels. <paramref name="parentIsDescendant"/> refuses a move under itself or its own sub-tree.</summary>
    public Result Move(DiagnosisCategory? parent, bool parentIsDescendant, int subtreeHeight, int sequence, DateTimeOffset now, Guid? by)
    {
        if (parent is not null && (parent.Id == Id || parentIsDescendant))
        {
            return DiagnosisErrors.CategoryMoveCycle;
        }

        int level = parent is null ? 1 : parent.Level + 1;
        if (level + subtreeHeight - 1 > MaxLevel)
        {
            return DiagnosisErrors.CategoryTooDeep;
        }

        ParentId = parent?.Id;
        Level = level;
        Sequence = sequence;
        Touch(now, by);
        return Result.Success();
    }

    /// <summary>Follows the parent when the parent moves (a sub-tree keeps its shape).</summary>
    public void SetLevel(int level) => Level = level;

    public void SetSequence(int sequence) => Sequence = sequence;

    public void SetActive(bool active, DateTimeOffset now, Guid? by)
    {
        if (IsActive != active)
        {
            IsActive = active;
            Touch(now, by);
        }
    }

    private void SetNames(string nameAr, string nameEn, string? descriptionAr, string? descriptionEn)
    {
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        DescriptionAr = string.IsNullOrWhiteSpace(descriptionAr) ? null : descriptionAr.Trim();
        DescriptionEn = string.IsNullOrWhiteSpace(descriptionEn) ? null : descriptionEn.Trim();
    }

    private void Touch(DateTimeOffset now, Guid? by)
    {
        UpdatedAt = now;
        UpdatedBy = by;
    }
}
