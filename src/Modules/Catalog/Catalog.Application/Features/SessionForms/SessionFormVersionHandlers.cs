using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Catalog.Application.Features.Entries;
using Catalog.Application.Features.MedicalLinks;
using Catalog.Contracts;
using Catalog.Contracts.SessionForms;
using Catalog.Domain;
using Catalog.Domain.SessionForms;
using Catalog.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.SessionForms;

/// <summary>What a version asks, as its content is stored.</summary>
internal sealed record SessionFormContent(IReadOnlyList<SessionFormQuestion> Questions, IReadOnlyList<RequiredAttachment> RequiredAttachments)
{
    public static SessionFormContent Of(SessionFormVersion version) =>
        JsonSerializer.Deserialize<SessionFormContent>(version.Content, JsonSerializerOptions.Web)!;
}

internal sealed class PublishSessionFormValidator : AbstractValidator<PublishSessionFormCommand>
{
    public PublishSessionFormValidator() => RuleFor(c => c.ReachesActiveIeps).NotNull();
}

internal sealed class PublishSessionFormHandler(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<PublishSessionFormCommand, DefinitionDetails>
{
    public async Task<Result<DefinitionDetails>> HandleAsync(PublishSessionFormCommand command, CancellationToken ct = default)
    {
        Result<ReferenceDefinition> form = await SessionFormChanges.LockAsync(db, command.Id, command.ExpectedVersion, ct);
        if (form.IsFailure)
        {
            return form.Error;
        }

        string draft = form.Value!.Attributes;
        SessionFormVersion? latest = await db.LatestSessionFormVersions().AsNoTracking().FirstOrDefaultAsync(v => v.SessionFormId == command.Id, ct);
        if (latest is not null && SessionFormVersions.IsPublishedAs(draft, latest))
        {
            return CatalogErrors.SessionFormUnchanged;
        }

        db.SessionFormVersions.Add(SessionFormVersion.Publish(
            command.Id, (latest?.Number ?? 0) + 1, SessionFormVersions.ContentOf(draft).ToJsonString(), command.ReachesActiveIeps!.Value,
            clock.GetUtcNow(), user.UserId));
        return await SessionFormChanges.SaveAsync(db, engine, command.Id, ct);
    }
}

/// <summary>An edit of the entry, so that its history has it. Without changes it changes nothing.</summary>
internal sealed class DiscardSessionFormDraftHandler(CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine)
    : ICommandHandler<DiscardSessionFormDraftCommand, DefinitionDetails>
{
    public async Task<Result<DefinitionDetails>> HandleAsync(DiscardSessionFormDraftCommand command, CancellationToken ct = default)
    {
        Result<ReferenceDefinition> form = await SessionFormChanges.LockAsync(db, command.Id, command.ExpectedVersion, ct);
        if (form.IsFailure)
        {
            return form.Error;
        }

        if (await db.LatestSessionFormVersions().AsNoTracking().FirstOrDefaultAsync(v => v.SessionFormId == command.Id, ct) is not { } latest)
        {
            return CatalogErrors.SessionFormNeverPublished;
        }

        DefinitionInput input = EntryReads.InputOf(form.Value!);
        SessionFormVersions.Restore(input.Attributes!, latest);
        return await engine.UpdateAsync(CatalogDefinitions.SessionForm, command.Id, input, expectedVersion: null, ct);
    }
}

internal sealed class ApplySessionFormToActiveHandler(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<ApplySessionFormToActiveCommand, DefinitionDetails>
{
    public async Task<Result<DefinitionDetails>> HandleAsync(ApplySessionFormToActiveCommand command, CancellationToken ct = default)
    {
        Result<ReferenceDefinition> form = await SessionFormChanges.LockAsync(db, command.Id, command.ExpectedVersion, ct);
        if (form.IsFailure)
        {
            return form.Error;
        }

        SessionFormVersion? latest = await db.LatestSessionFormVersions().FirstOrDefaultAsync(v => v.SessionFormId == command.Id, ct);
        if (latest is null || command.Number < 1 || command.Number > latest.Number)
        {
            return CatalogErrors.SessionFormVersionNotFound;
        }

        if (command.Number != latest.Number)
        {
            return CatalogErrors.SessionFormVersionNotLatest;
        }

        if (latest.ReachesActiveIeps)
        {
            return CatalogErrors.SessionFormVersionApplied;
        }

        latest.ApplyToActive(clock.GetUtcNow(), user.UserId);
        return await SessionFormChanges.SaveAsync(db, engine, command.Id, ct);
    }
}

internal sealed class GetSessionFormVersionsHandler(CatalogDbContext db, IEnumerable<ISessionFormUsage> usage, IUserNameLookup userNames)
    : IQueryHandler<GetSessionFormVersionsQuery, SessionFormVersionsPage>
{
    public async Task<Result<SessionFormVersionsPage>> HandleAsync(GetSessionFormVersionsQuery query, CancellationToken ct = default)
    {
        if (await MedicalLinkReader.FindAsync(db, CatalogDefinitions.SessionForm, query.Id, ct) is not { } form)
        {
            return MedicalLinkReader.NotFound(CatalogDefinitions.SessionForm);
        }

        List<SessionFormVersion> versions = await db.SessionFormVersions.AsNoTracking()
            .Where(v => v.SessionFormId == query.Id).OrderByDescending(v => v.Number).ToListAsync(ct);
        IReadOnlyDictionary<Guid, UserDisplayName> names = await userNames.GetNamesAsync(
            versions.SelectMany(v => new[] { v.PublishedBy, v.AppliedBy }).OfType<Guid>().Distinct(), ct);
        int active = 0;
        foreach (ISessionFormUsage source in usage)
        {
            active += await source.CountActiveIepsAsync(query.Id, ct);
        }

        return new SessionFormVersionsPage(
            versions.Count == 0 || !SessionFormVersions.IsPublishedAs(form.Attributes, versions[0]), active, [.. versions.Select(ItemOf)]);

        SessionFormVersionItem ItemOf(SessionFormVersion v)
        {
            var content = SessionFormContent.Of(v);
            (UserDisplayName? publisher, UserDisplayName? applier) = (NameOf(v.PublishedBy), NameOf(v.AppliedBy));
            return new SessionFormVersionItem(
                v.Number, v.PublishedAt, v.PublishedBy, publisher?.Name, publisher?.NameEn,
                v.ReachesActiveIeps, v.AppliedAt, v.AppliedBy, applier?.Name, applier?.NameEn,
                content.Questions, content.RequiredAttachments);
        }

        UserDisplayName? NameOf(Guid? user) => user is { } id ? names.GetValueOrDefault(id) : null;
    }
}

internal sealed class ListSessionFormDraftsHandler(CatalogDbContext db) : IQueryHandler<ListSessionFormDraftsQuery, IReadOnlyList<SessionFormDraft>>
{
    public async Task<Result<IReadOnlyList<SessionFormDraft>>> HandleAsync(ListSessionFormDraftsQuery query, CancellationToken ct = default)
    {
        var forms = await db.Definitions.AsNoTracking().Where(d => d.Type == CatalogDefinitions.SessionForm)
            .OrderBy(d => d.Code).Select(d => new { d.Id, d.Attributes }).ToListAsync(ct);
        Dictionary<Guid, SessionFormVersion> latest = await db.LatestSessionFormVersions().AsNoTracking().ToDictionaryAsync(v => v.SessionFormId, ct);
        return Result.Success<IReadOnlyList<SessionFormDraft>>(
        [
            .. forms.Where(f => !latest.TryGetValue(f.Id, out SessionFormVersion? version) || !SessionFormVersions.IsPublishedAs(f.Attributes, version))
                .Select(f => new SessionFormDraft(f.Id, latest.ContainsKey(f.Id))),
        ]);
    }
}

internal static class SessionFormChanges
{
    /// <summary>One change of a form at a time, over what the caller has seen: it is read after the lock. Without the version that they saw nothing is
    /// changed.</summary>
    public static async Task<Result<ReferenceDefinition>> LockAsync(CatalogDbContext db, Guid id, uint? expectedVersion, CancellationToken ct)
    {
        await db.LockDefinitionAsync(id, ct);
        return await MedicalLinkReader.FindAsync(db, CatalogDefinitions.SessionForm, id, ct) is not { } form
            ? MedicalLinkReader.NotFound(CatalogDefinitions.SessionForm)
            : expectedVersion != form.Version ? ConcurrencyErrors.Conflict : form;
    }

    /// <summary>Saves a change of the versions, which gives the entry another version too: a save over what was read before is then refused.
    /// Nothing in the entry changes, so its history has no line of it.</summary>
    public static async Task<Result<DefinitionDetails>> SaveAsync(
        CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, Guid id, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        await db.Definitions.Where(d => d.Id == id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Revision, d => d.Revision), ct);
        return await engine.GetAsync(CatalogDefinitions.SessionForm, id, ct);
    }
}
