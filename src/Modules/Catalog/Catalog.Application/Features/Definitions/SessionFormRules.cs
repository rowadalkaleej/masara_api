using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Domain;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Definitions;

/// <summary>
/// Session forms: one is for a discipline, and may name a category or a diagnosis, not both. The seeded shared default
/// form is the only one without a discipline: no other is made, it never becomes the form of a discipline, and it is never
/// deleted.
/// Its questions are <c>{ id?, text: { ar, en }, timing, required? }</c> in the order given, its required attachments
/// <c>{ id?, fileKind }</c>. One sent without an id is new and gets one, so a later step can tell an edited question from
/// another. A form with neither is complete. These two are the Draft of the form: an IEP asks a published version.
/// </summary>
internal sealed class SessionFormRule(CatalogDbContext db) : IDefinitionRule
{
    private const int MaxQuestions = 100;
    private const int MaxAttachments = 20;
    private const int MaxTextLength = 2000;
    private static readonly string[] LinkNames = [A.Discipline, A.Category, A.Diagnosis];

    public string Type => CatalogDefinitions.SessionForm;

    public Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        List<FieldError> errors = [.. LinkErrors(context)];
        ReadList(context.Attributes, A.Questions, MaxQuestions, errors, ReadQuestion);
        ReadList(context.Attributes, A.RequiredAttachments, MaxAttachments, errors,
            (sent, clean, at, found) => ReadOneOf(sent, clean, "fileKind", CatalogDefinitions.FileKinds, at, found));
        return Task.FromResult(new DefinitionRuleResult(errors));
    }

    public Error? CheckDelete(ReferenceDefinition definition) => IsSharedDefault(definition) ? CatalogErrors.SharedDefaultFormNotDeleted : null;

    /// <summary>Its versions go with it: no IEP has the form, or it would be in use.</summary>
    public async Task ApplyDeleteAsync(ReferenceDefinition definition, CancellationToken ct = default) =>
        db.SessionFormVersions.RemoveRange(await db.SessionFormVersions.Where(v => v.SessionFormId == definition.Id).ToListAsync(ct));

    private static bool IsSharedDefault(ReferenceDefinition form) => DefinitionAttributes.Parse(form.Attributes)[A.Discipline] is null;

    private static IEnumerable<FieldError> LinkErrors(DefinitionRuleContext context)
    {
        JsonObject attributes = context.Attributes;
        if (context.Existing is { } existing && IsSharedDefault(existing))
        {
            foreach (string link in LinkNames.Where(l => attributes[l] is not null))
            {
                yield return new($"attributes.{link}", "validation.not_allowed", "The shared default form is for everyone.");
            }

            yield break;
        }

        if (attributes[A.Discipline] is null)
        {
            yield return new("attributes.discipline", "catalog.session_forms.shared_default_exists",
                "Choose a discipline. Only the shared default form has none, and there is one already.");
        }

        if (attributes[A.Category] is not null && attributes[A.Diagnosis] is not null)
        {
            yield return new("attributes.diagnosis", "validation.not_allowed", "Name a category or a diagnosis, not both.");
        }
    }

    /// <summary>Replaces a list of the form with its normalized items, an absent list with an empty one. Anything else sent
    /// with an item is not stored.</summary>
    private static void ReadList(
        JsonObject attributes, string name, int max, List<FieldError> errors, Action<JsonObject, JsonObject, string, List<FieldError>> readItem)
    {
        string field = $"attributes.{name}";
        JsonNode? given = attributes[name];
        JsonArray items = [];
        attributes[name] = items;
        if (given is null)
        {
            return;
        }

        if (given is not JsonArray sent || sent.Count > max)
        {
            errors.Add(new(field, "validation.invalid", $"A list of at most {max}."));
            return;
        }

        HashSet<Guid> ids = [];
        for (int i = 0; i < sent.Count; i++)
        {
            string at = string.Create(CultureInfo.InvariantCulture, $"{field}[{i}]");
            if (sent[i] is not JsonObject item)
            {
                errors.Add(new(at, "validation.invalid", "The value is not valid."));
                continue;
            }

            var id = Guid.CreateVersion7();
            if (item["id"] is not null && (!Guid.TryParse(LabelInput.Text(item, "id"), out id) || !ids.Add(id)))
            {
                errors.Add(new($"{at}.id", "validation.invalid", "The id given by the catalog, once in the list, or none for a new one."));
            }

            JsonObject clean = new() { ["id"] = id.ToString() };
            readItem(item, clean, at, errors);
            items.Add(clean);
        }
    }

    private static void ReadQuestion(JsonObject question, JsonObject clean, string at, List<FieldError> errors)
    {
        JsonObject text = question["text"] as JsonObject ?? [];
        if (LabelInput.Text(text, "ar") is { Length: <= MaxTextLength } ar && LabelInput.Text(text, "en") is { Length: <= MaxTextLength } en)
        {
            clean["text"] = new JsonObject { ["ar"] = ar, ["en"] = en };
        }
        else
        {
            errors.Add(new($"{at}.text", "validation.invalid", $"Write it in Arabic and in English, at most {MaxTextLength} characters each."));
        }

        ReadOneOf(question, clean, "timing", CatalogDefinitions.QuestionTimings, at, errors);

        JsonValueKind required = question["required"]?.GetValueKind() ?? JsonValueKind.False;
        clean["required"] = required == JsonValueKind.True;
        if (required is not (JsonValueKind.True or JsonValueKind.False))
        {
            errors.Add(new($"{at}.required", "validation.invalid", "True or false."));
        }
    }

    private static void ReadOneOf(JsonObject item, JsonObject clean, string name, IReadOnlyList<string> values, string at, List<FieldError> errors)
    {
        string? given = LabelInput.Text(item, name);
        clean[name] = values.FirstOrDefault(v => v.Equals(given, StringComparison.OrdinalIgnoreCase));
        if (clean[name] is null)
        {
            errors.Add(new($"{at}.{name}", given is null ? "validation.required" : "validation.invalid", $"One of: {string.Join(", ", values)}."));
        }
    }
}
