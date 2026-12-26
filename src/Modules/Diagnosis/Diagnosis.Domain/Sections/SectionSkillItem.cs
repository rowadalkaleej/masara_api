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
    public const int ChecklistSectionMaxLength = 200;

    private readonly List<SectionItemPlace> places = [];
    private readonly List<ItemProposal> proposals = [];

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

    /// <summary>Whether it was offered with the discipline or added by hand. False when only a checklist brought it: then it goes
    /// with the last version that has it.</summary>
    public bool IsByItself { get; private set; }

    /// <summary>One for each checklist it is on; none on an item that came from no checklist.</summary>
    public IReadOnlyList<SectionItemPlace> Places => places;

    /// <summary>The one it is shown at: that of the checklist added last.</summary>
    public SectionItemPlace? Place => places.MaxBy(p => p.Position);

    /// <summary>From 0 to 10, on a rating item only.</summary>
    [AuditIgnore]
    public int? Rating { get; private set; }

    /// <summary>In the unit of the item, on a quantity only.</summary>
    [AuditIgnore]
    public decimal? Value { get; private set; }

    /// <summary>On a yes or no item only.</summary>
    [AuditIgnore]
    public YesNoAnswer? YesNo { get; private set; }

    /// <summary>Always there on an item that is not assessed: it says why.</summary>
    [AuditIgnore]
    public string? Note { get; private set; }

    /// <summary>The note is for the school only.</summary>
    public bool IsNoteInternal { get; private set; }
    public Guid AddedBy { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }
    public Guid? RemovedBy { get; private set; }

    /// <summary>Null while it is on the section.</summary>
    public DateTimeOffset? RemovedAt { get; private set; }

    /// <summary>The replaced ones too, when they are loaded.</summary>
    public IReadOnlyList<ItemProposal> Proposals => proposals;

    /// <summary>What was proposed when the section was last signed. It stays when the section is returned.</summary>
    public ItemProposal? Proposal => proposals.SingleOrDefault(p => p.ReplacedAt is null);

    /// <summary>What the Supervisor confirmed at the approval; null on an item they had nothing to decide about.</summary>
    public ItemDecision? Decision { get; private set; }

    public static SectionSkillItem Put(Guid sectionId, int position, PickedSkillItem item, bool isByItself, Guid by, DateTimeOffset now) => new()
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
        IsByItself = isByItself,
        AddedBy = by,
        AddedAt = now,
    };

    /// <summary>The same item for a section of a later diagnosis: what it asks and its places on the checklists that
    /// <paramref name="isKept"/> names, without the answer.</summary>
    /// <param name="asksNow">What it asks from now on, null for the same as here.</param>
    public SectionSkillItem CopyTo(Guid sectionId, PickedSkillItem? asksNow, Func<Guid, bool> isKept, Guid by, DateTimeOffset now)
    {
        SectionSkillItem copy = Put(sectionId, Position, asksNow ?? ToPicked(), IsByItself, by, now);
        copy.PlaceOn(places.Where(p => isKept(p.ChecklistId)));
        return copy;
    }

    /// <summary>Gives it its place on a checklist, beside those it has. What it asks and its answer stay.</summary>
    public void PlaceOn(Guid checklistId, string sectionAr, string sectionEn, int position)
    {
        places.Add(SectionItemPlace.On(Id, checklistId, sectionAr, sectionEn, position));
        Position = position;
    }

    /// <summary>Makes it the one of a checklist that was taken off the section: with its places, and by itself only if that one
    /// was.</summary>
    public void PlaceAs(SectionSkillItem removed)
    {
        IsByItself = removed.IsByItself;
        PlaceOn(removed.places);
    }

    private void PlaceOn(IEnumerable<SectionItemPlace> known)
    {
        foreach (SectionItemPlace place in known.OrderBy(p => p.Position))
        {
            PlaceOn(place.ChecklistId, place.SectionAr, place.SectionEn, place.Position);
        }
    }

    /// <summary>What it asks, to put it on the section again.</summary>
    public PickedSkillItem ToPicked() => new(
        SkillItemId, NameAr, NameEn, Type, Type == SkillItemType.Quantity ? new QuantityMeasure(UnitAr, UnitEn, Target!.Value, Direction!.Value) : null,
        new PickedEntry(SkillAreaId, SkillAreaCode, SkillAreaNameAr, SkillAreaNameEn), AgeFromMonths, AgeToMonths);

    /// <summary>Replaces the answer and its note; nulls empty them. <paramref name="rating"/> is as it was sent, so that half a
    /// point is refused and not rounded.</summary>
    public Result Answer(decimal? rating, decimal? value, YesNoAnswer? yesNo, string? note, bool isNoteInternal)
    {
        if (rating is not null && Type != SkillItemType.Rating || value is not null && Type != SkillItemType.Quantity
            || yesNo is not null && Type != SkillItemType.YesNo)
        {
            return DiagnosisErrors.AnswerDoesNotFit;
        }

        if (rating is { } sent && (sent is < LowestRating or > HighestRating || decimal.Truncate(sent) != sent))
        {
            return DiagnosisErrors.RatingOutOfRange;
        }

        if (yesNo == YesNoAnswer.NotAssessed && OptionalText.Clean(note) is null)
        {
            return DiagnosisErrors.NotAssessedNeedsNote;
        }

        Rating = (int?)rating;
        Value = value;
        YesNo = yesNo;
        Note = OptionalText.Clean(note);
        IsNoteInternal = isNoteInternal;
        return Result.Success();
    }

    /// <summary>As the section results read it.</summary>
    public SkillItem ToSkillItem() => new(
        SkillItemId,
        Type switch
        {
            SkillItemType.Rating => new SkillItemAnswer.Rating(Rating),
            SkillItemType.Quantity => new SkillItemAnswer.Quantity(Target!.Value, Direction == QuantityDirection.HigherIsBetter, Value),
            _ => new SkillItemAnswer.YesNo(YesNo),
        },
        AgeFromMonths, AgeToMonths, [.. places.Select(p => new ChecklistPlace(p.ChecklistId, p.SectionKey, SkillAreaId, p.Position))]);

    public void Propose(DecidedItem proposed, Guid by, DateTimeOffset now) => proposals.Add(ItemProposal.Of(proposed, by, now));

    public void Confirm(DecidedItem decided, Guid by, DateTimeOffset now) => Decision = ItemDecision.Of(decided, by, now);

    public void Remove(Guid by, DateTimeOffset now)
    {
        RemovedBy = by;
        RemovedAt = now;
    }
}
