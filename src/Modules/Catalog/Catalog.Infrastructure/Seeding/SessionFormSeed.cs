using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Domain.SessionForms;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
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

    /// <summary>Its version 1, once: it is published from the first start.</summary>
    public static async Task PublishAsync(CatalogDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        ReferenceDefinition form = await db.Definitions.AsNoTracking().SingleAsync(d => d.Type == C.SessionForm && d.Code == SharedDefault.Code, ct);
        if (!await db.SessionFormVersions.AnyAsync(v => v.SessionFormId == form.Id, ct))
        {
            db.SessionFormVersions.Add(SessionFormVersion.Publish(
                form.Id, 1, SessionFormVersions.ContentOf(form.Attributes).ToJsonString(), reachesRunningIeps: true, now, by: null));
            await db.SaveChangesAsync(ct);
        }
    }
}
