using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts.Checklists;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharedKernel;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>
/// The school's speech and language assessment, loaded from a file of the checklist template the way a maintainer loads
/// one. The file names its skill areas and strategies by code. Like the other starter definitions it is created once, and
/// never again after a maintainer deleted it.
/// </summary>
internal static partial class ChecklistSeed
{
    private const string Code = "CLA";

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        CatalogDbContext db = services.GetRequiredService<CatalogDbContext>();
        if (await db.Set<DefinitionSeedMarker>().AnyAsync(m => m.Type == C.Checklist && m.Code == Code, ct)
            || await db.Definitions.AnyAsync(d => d.Type == C.Checklist && d.Code == Code, ct)
            || await db.Definitions.Where(d => d.Type == C.Discipline && d.Code == "SLT").Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct) is not { } speech)
        {
            return;
        }

        DefinitionInput checklist = new()
        {
            Code = Code,
            NameAr = "التقييم اللغوي الشامل للأطفال",
            NameEn = "Comprehensive language assessment",
            Attributes = JsonNode.Parse($$"""{ "discipline": "{{speech}}", "masteryRule": { "percent": 80, "sessions": 3, "consecutive": true } }""")!.AsObject(),
        };

        // In a scope of its own, so that a load that fails leaves nothing behind for the seeds after it.
        await using AsyncServiceScope scope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        Result<ChecklistDetails> loaded = await scope.ServiceProvider.GetRequiredService<ICommandHandler<LoadChecklistCommand, ChecklistDetails>>()
            .HandleAsync(new LoadChecklistCommand(null, checklist, await FileAsync(ct), null), ct);
        if (loaded.IsFailure)
        {
            // Without the marker the next start tries again: a skill area that a maintainer made inactive may be back.
            LogNotLoaded(services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ChecklistSeed)), Reason(loaded.Error));
            return;
        }

        db.Add(DefinitionSeedMarker.Create(C.Checklist, Code, services.GetRequiredService<TimeProvider>().GetUtcNow()));
        await db.SaveChangesAsync(ct);
    }

    private static async Task<byte[]> FileAsync(CancellationToken ct)
    {
        await using Stream file = typeof(ChecklistSeed).Assembly.GetManifestResourceStream("comprehensive-language-assessment.xlsx")!;
        byte[] content = new byte[file.Length];
        await file.ReadExactlyAsync(content, ct);
        return content;
    }

    private static string Reason(Error error) =>
        error.Extensions?.GetValueOrDefault("preview") is ChecklistLoadPreview preview ? string.Join("; ", preview.Errors.Take(5).Select(e => $"row {e.Row} {e.Column} {e.Code}"))
        : error is ValidationError invalid ? string.Join("; ", invalid.Errors.Select(e => $"{e.Field} {e.Code}"))
        : error.Code;

    [LoggerMessage(Level = LogLevel.Warning, Message = "The starter checklist was not loaded: {Reason}.")]
    private static partial void LogNotLoaded(ILogger logger, string reason);
}
