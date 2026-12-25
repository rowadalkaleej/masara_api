using System.Text.Json;
using System.Text.Json.Nodes;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Checklists;

/// <summary>What the objective made from an item says beside the item's own words.</summary>
internal static class ChecklistObjective
{
    /// <summary>Until a maintainer writes another on the objective's own page.</summary>
    private static readonly LocalizedText Condition = new("أثناء أنشطة اليوم الدراسي", "During the activities of the school day");

    public static JsonObject New() => new() { [A.Condition] = Texts.Json(Condition) };

    /// <summary>
    /// A quantity item is measured as itself: the objective has no target of its own, so its target is the item's. The other
    /// items are measured by the percent of the checklist. Either way the target is reached in the sessions of the checklist.
    /// </summary>
    /// <param name="quantity">Null for an item of another type.</param>
    public static void Measure(JsonObject attributes, ItemQuantity? quantity, ChecklistMasteryRule rule)
    {
        attributes[A.Criterion] = Texts.Json(quantity is null
            ? new LocalizedText($"بنسبة {rule.Percent}٪ على الأقل", $"At least {rule.Percent}% correct")
            : CriterionOf(quantity));
        attributes[A.MeasurementType] = quantity is null ? CatalogDefinitions.PercentCorrectType : CatalogDefinitions.QuantityType;
        attributes[A.Target] = quantity is null ? rule.Percent : null;
        attributes[A.MasteryRule] = JsonSerializer.SerializeToNode(new MasteryRule(rule.Sessions, rule.Consecutive), JsonSerializerOptions.Web);
    }

    /// <summary>"The target or more (words per minute)". Without the number, which is shown beside it: the target can be
    /// changed on the item's own page, and the text would keep the old one.</summary>
    private static LocalizedText CriterionOf(ItemQuantity quantity)
    {
        (LocalizedText unit, bool higher) = (quantity.Unit, quantity.HigherIsBetter);
        return new(
            $"القيمة المستهدفة أو {(higher ? "أكثر" : "أقل")} ({unit.Ar ?? unit.En})", $"The target or {(higher ? "more" : "less")} ({unit.En ?? unit.Ar})");
    }
}
