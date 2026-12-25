using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>The shared default form, for no discipline. Its questions wait for content.</summary>
internal static class SessionFormSeed
{
    public static SeedDefinition SharedDefault { get; } =
        new(C.SessionForm, "DEFAULT", "نموذج الجلسة الافتراضي المشترك", "Shared default session form")
        {
            Attributes = new JsonObject { ["questions"] = new JsonArray(), ["requiredAttachments"] = new JsonArray() },
        };
}
