using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using FluentValidation;
using Identity.Contracts;
using Identity.Contracts.SecurityEvents;
using Identity.Domain.Access;
using Identity.Domain.SecurityEvents;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.SecurityEvents;

internal static class SecurityEventTypes
{
    public static string Name(SecurityEventType type) => JsonNamingPolicy.CamelCase.ConvertName(type.ToString());

    public static bool TryParse(string? value, out SecurityEventType type) =>
        Enum.TryParse(value, ignoreCase: true, out type) && Enum.IsDefined(type);
}

internal sealed class ListSecurityEventsHandler(IdentityModuleDbContext db, ScopeContext scope)
    : IQueryHandler<ListSecurityEventsQuery, PageResponse<SecurityEventItem>>
{
    private static readonly string BranchScope = nameof(ScopeType.Branch);

    public async Task<Result<PageResponse<SecurityEventItem>>> HandleAsync(ListSecurityEventsQuery query, CancellationToken ct = default)
    {
        IQueryable<SecurityEvent> events = db.SecurityEvents.AsNoTracking();

        if (!await scope.HoldsOrganizationWideAsync(IdentityPermissions.SecurityEventsView, ct))
        {
            Guid[] branches = [.. await scope.GetAccessibleBranchIdsAsync(IdentityPermissions.SecurityEventsView, ct)];
            events = events.Where(e =>
                e.ScopeType == BranchScope && branches.Contains(e.ScopeId!.Value)
                || e.ScopeType == null && e.TargetUserId != null && db.Assignments.Any(a =>
                    a.UserId == e.TargetUserId && a.ScopeType == ScopeType.Branch && branches.Contains(a.ScopeId!.Value)));
        }

        if (SecurityEventTypes.TryParse(query.Type, out SecurityEventType type))
        {
            events = events.Where(e => e.Type == type);
        }

        if (query.UserId is { } userId)
        {
            events = events.Where(e => e.TargetUserId == userId || e.ActorUserId == userId);
        }

        if (query.BranchId is { } branchId)
        {
            events = events.Where(e => e.ScopeType == BranchScope && e.ScopeId == branchId);
        }

        if (query.From is { } from)
        {
            events = events.Where(e => e.OccurredAt >= from);
        }

        if (query.To is { } to)
        {
            events = events.Where(e => e.OccurredAt < to);
        }

        (int page, int pageSize) = PageResponse<SecurityEventItem>.Normalize(query.Page, query.PageSize);
        int total = await events.CountAsync(ct);
        List<SecurityEvent> rows = PageWindow.TrySkip(page, pageSize, out int skip)
            ? await events.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Skip(skip).Take(pageSize).ToListAsync(ct)
            : [];

        Guid[] people = [.. rows.SelectMany(e => new[] { e.ActorUserId, e.TargetUserId }).OfType<Guid>().Distinct()];
        var names = await db.Users.AsNoTracking()
            .Where(u => people.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.FullNameEn })
            .ToDictionaryAsync(u => u.Id, ct);

        return new PageResponse<SecurityEventItem>(
            [.. rows.Select(e =>
            {
                var actor = e.ActorUserId is { } actorId ? names.GetValueOrDefault(actorId) : null;
                var target = e.TargetUserId is { } targetId ? names.GetValueOrDefault(targetId) : null;
                return new SecurityEventItem(
                    e.Id,
                    SecurityEventTypes.Name(e.Type),
                    e.OccurredAt,
                    e.ActorUserId,
                    actor?.FullName,
                    actor?.FullNameEn,
                    e.TargetUserId,
                    target?.FullName,
                    target?.FullNameEn,
                    e.TargetEmail,
                    e.ScopeType is null ? null : JsonNamingPolicy.CamelCase.ConvertName(e.ScopeType),
                    e.ScopeId,
                    e.IpAddress?.ToString(),
                    e.UserAgent,
                    string.IsNullOrWhiteSpace(e.Details) ? null : JsonElement.Parse(e.Details));
            })],
            page,
            pageSize,
            total);
    }
}

internal sealed class ListSecurityEventsValidator : AbstractValidator<ListSecurityEventsQuery>
{
    public ListSecurityEventsValidator()
    {
        RuleFor(q => q.Type).Must(t => t is null || SecurityEventTypes.TryParse(t, out _)).WithErrorCode("validation.invalid");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From < q.To).WithErrorCode("validation.invalid")
            .WithName("to");
    }
}

internal sealed class GetSecurityEventTypesHandler : IQueryHandler<GetSecurityEventTypesQuery, IReadOnlyList<string>>
{
    private static readonly IReadOnlyList<string> All = [.. Enum.GetValues<SecurityEventType>().Select(SecurityEventTypes.Name)];

    public Task<Result<IReadOnlyList<string>>> HandleAsync(GetSecurityEventTypesQuery query, CancellationToken ct = default) =>
        Task.FromResult(Result.Success(All));
}

/// <summary>Deletes security events older than <c>security.activity.retentionDays</c> (default 365). Idempotent.</summary>
internal sealed class SecurityEventRetentionJob(
    IdentityModuleDbContext db,
    Configuration.Contracts.Settings.ISettingsReader settings,
    TimeProvider clock) : BuildingBlocks.Jobs.IPeriodicJob
{
    public string Name => "identity.security-event-retention";

    public async Task RunAsync(CancellationToken ct)
    {
        int days = await settings.GetEffectiveAsync<int>(
            IdentitySettings.ActivityRetentionDays, Configuration.Contracts.Settings.SettingScope.Global, ct);
        if (days <= 0)
        {
            // A missing or mistyped setting must never mean "delete the whole log".
            return;
        }

        DateTimeOffset cutoff = clock.GetUtcNow() - TimeSpan.FromDays(days);
        await db.SecurityEvents.Where(e => e.OccurredAt < cutoff).ExecuteDeleteAsync(ct);
    }
}
