using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Domain.SessionForms;
using Microsoft.EntityFrameworkCore;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Infrastructure.Persistence;

/// <summary>Reads of the published versions of session forms. The latest one of a form has the highest number.</summary>
internal static class SessionFormVersions
{
    /// <summary>Of every form that was ever published.</summary>
    public static IQueryable<SessionFormVersion> LatestSessionFormVersions(this CatalogDbContext db) =>
        db.SessionFormVersions.Where(v => !db.SessionFormVersions.Any(n => n.SessionFormId == v.SessionFormId && n.Number > v.Number));

    /// <summary>The latest version of each of these forms, by the id of the form. One that was never published is absent.</summary>
    public static Task<Dictionary<Guid, SessionFormVersion>> LatestSessionFormVersionsAsync(this CatalogDbContext db, Guid[] formIds, CancellationToken ct) =>
        db.LatestSessionFormVersions().AsNoTracking().Where(v => formIds.Contains(v.SessionFormId)).ToDictionaryAsync(v => v.SessionFormId, ct);

    /// <summary>The part of the entry that has a Draft: what a version keeps of it.</summary>
    /// <param name="attributes">Of the entry.</param>
    public static JsonObject ContentOf(string attributes)
    {
        JsonObject all = DefinitionAttributes.Parse(attributes);
        return new JsonObject
        {
            [A.Questions] = all[A.Questions]?.DeepClone() ?? new JsonArray(),
            [A.RequiredAttachments] = all[A.RequiredAttachments]?.DeepClone() ?? new JsonArray(),
        };
    }

    /// <summary>Puts what the version has in the place of the Draft.</summary>
    /// <param name="attributes">Of the entry. The others stay.</param>
    public static void Restore(JsonObject attributes, SessionFormVersion version)
    {
        foreach ((string name, JsonNode? value) in JsonNode.Parse(version.Content)!.AsObject())
        {
            attributes[name] = value?.DeepClone();
        }
    }

    /// <summary>Whether the Draft is what the version has. By value, because PostgreSQL returns <c>jsonb</c> with its own spacing and
    /// property order.</summary>
    /// <param name="attributes">Of the entry.</param>
    public static bool IsPublishedAs(string attributes, SessionFormVersion version) =>
        JsonNode.DeepEquals(ContentOf(attributes), JsonNode.Parse(version.Content));
}
