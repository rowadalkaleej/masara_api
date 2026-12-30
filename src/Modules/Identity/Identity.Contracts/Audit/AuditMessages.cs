using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Identity.Contracts.Audit;

/// <summary><c>GET /api/v1/audit</c> (<c>audit.view</c>).</summary>
public sealed record ListAuditQuery(
    string? Module, string? Entity, string? EntityId, DateTimeOffset? From, DateTimeOffset? To, int Page = 1, int PageSize = 20)
    : IQuery<PageResponse<AuditEntry>>;
