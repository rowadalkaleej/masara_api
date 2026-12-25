using SharedKernel;

namespace Catalog.Application.Features.Checklists;

/// <summary>The errors of one item, under its place in the list.</summary>
internal sealed class ItemErrors(string at)
{
    private readonly List<FieldError> all = [];

    public IReadOnlyList<FieldError> All => all;

    public void Add(string field, string code, string detail) => all.Add(new FieldError(at + field, code, detail));

    /// <summary>The id of the entry the engine saved, or its errors under the item's own field names.</summary>
    public Guid? Accept(Result<Guid> saved, Func<string, string> fieldOf, string otherwise)
    {
        if (saved.IsSuccess)
        {
            return saved.Value;
        }

        if (saved.Error is ValidationError invalid)
        {
            foreach (FieldError e in invalid.Errors)
            {
                Add(fieldOf(e.Field), e.Code, e.Detail);
            }
        }
        else
        {
            Add(otherwise, saved.Error.Code, saved.Error.Description);
        }

        return null;
    }
}

/// <summary>The fields of the forms behind an item, as the item names them.</summary>
internal static class ItemFields
{
    public static string OfSkillItem(string field) => field switch
    {
        "parentId" => ".skillArea",
        "nameAr" => ".name.ar",
        "nameEn" => ".name.en",
        "attributes.discipline" => ".id",
        _ => field.Replace("attributes", string.Empty, StringComparison.Ordinal),
    };

    public static string OfGoal(string field) => field switch
    {
        "nameAr" => ".goal.ar",
        "nameEn" => ".goal.en",
        "attributes.subject" => ".subject",
        _ => ".skillArea",
    };

    public static string OfObjective(string field) => field switch
    {
        "attributes.suggestedStrategy" => ".strategy",
        "attributes.suggestedFamilyActivity" => ".homeActivity",
        _ => ".goal",
    };
}
