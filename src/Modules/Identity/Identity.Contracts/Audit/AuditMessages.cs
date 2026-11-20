using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Identity.Contracts.Audit;

/// <summary>One row of the entity change audit (<c>shared.audit_logs</c>), as history tabs show it.</summary>
public sealed record AuditEntry(
    Guid Id,
    DateTimeOffset Timestamp,
    string Action,
    string EntityName,
    string? EntityId,
    string? Module,
    string? UserId,
    string? UserEmail,
    JsonElement? OldValues,
    JsonElement? NewValues,
    IReadOnlyList<string> ChangedColumns);

/// <summary><c>GET /api/v1/audit</c> (<c>audit.view</c>).</summary>
public sealed record ListAuditQuery(
    string? Module, string? Entity, string? EntityId, DateTimeOffset? From, DateTimeOffset? To, int Page = 1, int PageSize = 20)
    : IQuery<PageResponse<AuditEntry>>;
