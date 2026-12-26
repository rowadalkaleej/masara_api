using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using SharedKernel;

namespace Diagnosis.Domain.GuardianView;

/// <summary>
/// The skill items of an educational diagnosis that a Supervisor asks the guardians to answer, the parent items. There is one for
/// a diagnosis, from the first choice on. Its version covers the choice and the answers, and leaves those of the diagnosis and
/// its sections alone.
/// </summary>
internal sealed class ParentItemsRequest : IAuditable
{
    private readonly List<ParentItem> items = [];

    private ParentItemsRequest()
    {
    }

    public Guid EducationalDiagnosisId { get; private set; }

    /// <summary>Who chose the items last, also when they chose none.</summary>
    public Guid ChosenBy { get; private set; }
    public DateTimeOffset ChosenAt { get; private set; }
    public uint Version { get; private set; }

    /// <summary>Those that were ever chosen.</summary>
    public IReadOnlyList<ParentItem> Items => items;

    public static ParentItemsRequest For(Guid educationalDiagnosisId) => new() { EducationalDiagnosisId = educationalDiagnosisId };

    /// <summary>Makes these the chosen items; none turns the parent items off. The answers stay. The same choice again changes
    /// nothing, not even who made it.</summary>
    public void Choose(IReadOnlySet<Guid> sectionItemIds, Guid by, DateTimeOffset now)
    {
        if (sectionItemIds.SetEquals(items.Where(i => i.IsChosen).Select(i => i.SectionItemId)))
        {
            return;
        }

        items.AddRange(sectionItemIds.Except(items.Select(i => i.SectionItemId)).Select(id => ParentItem.For(EducationalDiagnosisId, id)));
        foreach (ParentItem item in items)
        {
            item.Choose(sectionItemIds.Contains(item.SectionItemId));
        }

        ChosenBy = by;
        ChosenAt = now;
    }

    /// <summary>Takes an item that left its section out of the choice. Nobody chose anew, so who asked and when stay.</summary>
    /// <returns>Whether it was chosen.</returns>
    public bool Drop(Guid sectionItemId)
    {
        if (items.SingleOrDefault(i => i.SectionItemId == sectionItemId && i.IsChosen) is not { } item)
        {
            return false;
        }

        item.Choose(false);
        return true;
    }
}

/// <summary>
/// A skill item the guardians are or were asked about, with their one shared answer. For information only: nothing is worked out
/// from it. The audit log says who answered and when, and leaves out the answer.
/// </summary>
internal sealed class ParentItem : IAuditable
{
    private ParentItem()
    {
    }

    /// <summary>The <see cref="SectionSkillItem"/>.</summary>
    public Guid SectionItemId { get; private set; }
    public Guid EducationalDiagnosisId { get; private set; }
    public bool IsChosen { get; private set; }

    [AuditIgnore]
    public int? Rating { get; private set; }

    [AuditIgnore]
    public decimal? Value { get; private set; }

    /// <summary>Yes or no: a guardian who does not know leaves it empty.</summary>
    [AuditIgnore]
    public YesNoAnswer? YesNo { get; private set; }

    [AuditIgnore]
    public string? Note { get; private set; }

    /// <summary>Null while there is no answer. A note alone is one.</summary>
    public Guid? AnsweredBy { get; private set; }
    public DateTimeOffset? AnsweredAt { get; private set; }

    public static ParentItem For(Guid educationalDiagnosisId, Guid sectionItemId) =>
        new() { EducationalDiagnosisId = educationalDiagnosisId, SectionItemId = sectionItemId };

    public void Choose(bool isChosen) => IsChosen = isChosen;

    /// <summary>Replaces the answer; all nulls take it back. The answer that is there already keeps who gave it and when.</summary>
    /// <param name="type">Of the skill item.</param>
    /// <param name="rating">As it was sent, so that half a point is refused and not rounded.</param>
    public Result Answer(SkillItemType type, decimal? rating, decimal? value, YesNoAnswer? yesNo, string? note, Guid by, DateTimeOffset now)
    {
        if (rating is not null && type != SkillItemType.Rating || value is not null && type != SkillItemType.Quantity
            || yesNo is not null && type != SkillItemType.YesNo)
        {
            return DiagnosisErrors.ParentAnswerDoesNotFit;
        }

        if (rating is { } sent && (sent is < SectionSkillItem.LowestRating or > SectionSkillItem.HighestRating || decimal.Truncate(sent) != sent))
        {
            return DiagnosisErrors.ParentRatingOutOfRange;
        }

        string? text = OptionalText.Clean(note);
        if ((Rating, Value, YesNo, Note) == ((int?)rating, value, yesNo, text))
        {
            return Result.Success();
        }

        bool isEmpty = rating is null && value is null && yesNo is null && text is null;
        Rating = (int?)rating;
        Value = value;
        YesNo = yesNo;
        Note = text;
        AnsweredBy = isEmpty ? null : by;
        AnsweredAt = isEmpty ? null : now;
        return Result.Success();
    }
}
