using Diagnosis.Domain.MedicalDiagnoses;
using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>Stored by name; the names are those of the catalog.</summary>
internal enum SkillItemType
{
    Rating,
    Quantity,
    YesNo,
}

/// <summary>Which side of the target is the good one. Stored by name; the names are those of the catalog.</summary>
internal enum QuantityDirection
{
    HigherIsBetter,
    LowerIsBetter,
}

/// <summary>What only a quantity has.</summary>
internal sealed record QuantityMeasure(string? UnitAr, string? UnitEn, decimal Target, QuantityDirection Direction);

/// <summary>A skill item as the catalog has it when it is put on a section.</summary>
internal sealed record PickedSkillItem(
    Guid Id, string NameAr, string NameEn, SkillItemType Type, QuantityMeasure? Quantity, PickedEntry SkillArea, int? AgeFromMonths, int? AgeToMonths);

/// <summary>
/// A skill item on a diagnosis section with its answer. What it asks is a copy that no catalog change touches; with the
/// answer it is what a <see cref="SkillItem"/> of the section results is made of. Removing it records who and when, and
/// adding it again is a new row. The audit log says that an answer changed and leaves out what it is.
/// </summary>
internal sealed class SectionSkillItem : IAuditable
{
    public const int LowestRating = 0;
    public const int HighestRating = 10;
    public const int UnitMaxLength = 50;

    private SectionSkillItem()
    {
    }

    public Guid Id { get; private set; }
    public Guid SectionId { get; private set; }
    public int Position { get; private set; }
    public Guid SkillItemId { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public SkillItemType Type { get; private set; }

    // A quantity has all of these, the other types none.
    public string? UnitAr { get; private set; }
    public string? UnitEn { get; private set; }
    public decimal? Target { get; private set; }
    public QuantityDirection? Direction { get; private set; }

    public Guid SkillAreaId { get; private set; }
    public string SkillAreaCode { get; private set; } = string.Empty;
    public string SkillAreaNameAr { get; private set; } = string.Empty;
    public string SkillAreaNameEn { get; private set; } = string.Empty;
    public int? AgeFromMonths { get; private set; }
    public int? AgeToMonths { get; private set; }

    /// <summary>From 0 to 10, on a rating item only.</summary>
    [AuditIgnore]
    public int? Rating { get; private set; }

    /// <summary>In the unit of the item, on a quantity only.</summary>
    [AuditIgnore]
    public decimal? Value { get; private set; }

    [AuditIgnore]
    public string? Note { get; private set; }

    /// <summary>The note is for the school only.</summary>
    public bool IsNoteInternal { get; private set; }
    public Guid AddedBy { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }
    public Guid? RemovedBy { get; private set; }

    /// <summary>Null while it is on the section.</summary>
    public DateTimeOffset? RemovedAt { get; private set; }

    public static SectionSkillItem Put(Guid sectionId, int position, PickedSkillItem item, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SectionId = sectionId,
        Position = position,
        SkillItemId = item.Id,
        NameAr = item.NameAr,
        NameEn = item.NameEn,
        Type = item.Type,
        UnitAr = item.Quantity?.UnitAr,
        UnitEn = item.Quantity?.UnitEn,
        Target = item.Quantity?.Target,
        Direction = item.Quantity?.Direction,
        SkillAreaId = item.SkillArea.Id,
        SkillAreaCode = item.SkillArea.Code,
        SkillAreaNameAr = item.SkillArea.NameAr,
        SkillAreaNameEn = item.SkillArea.NameEn,
        AgeFromMonths = item.AgeFromMonths,
        AgeToMonths = item.AgeToMonths,
        AddedBy = by,
        AddedAt = now,
    };

    /// <summary>Replaces the answer and its note; nulls empty them. <paramref name="rating"/> is as it was sent, so that half a
    /// point is refused and not rounded.</summary>
    public Result Answer(decimal? rating, decimal? value, string? note, bool isNoteInternal)
    {
        if (rating is not null && Type != SkillItemType.Rating || value is not null && Type != SkillItemType.Quantity)
        {
            return DiagnosisErrors.AnswerDoesNotFit;
        }

        if (rating is { } sent && (sent is < LowestRating or > HighestRating || decimal.Truncate(sent) != sent))
        {
            return DiagnosisErrors.RatingOutOfRange;
        }

        Rating = (int?)rating;
        Value = value;
        Note = OptionalText.Clean(note);
        IsNoteInternal = isNoteInternal;
        return Result.Success();
    }

    public void Remove(Guid by, DateTimeOffset now)
    {
        RemovedBy = by;
        RemovedAt = now;
    }
}
