using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using FluentValidation;
using Identity.Application.Features.Roles;
using Identity.Contracts;
using Identity.Contracts.Audit;
using Identity.Domain;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Audit;

/// <summary>
/// The entity change audit across modules (<c>shared.audit_logs</c>), newest first. Audit rows carry no
/// branch, so the list needs <c>audit.view</c> organization-wide; branch history stays on each record's own
/// history tab, which applies that record's scope.
/// </summary>
internal sealed class ListAuditHandler(IdentityModuleDbContext db, ScopeContext scope)
    : IQueryHandler<ListAuditQuery, PageResponse<AuditEntry>>
{
    public async Task<Result<PageResponse<AuditEntry>>> HandleAsync(ListAuditQuery query, CancellationToken ct = default)
    {
        if (!await scope.HoldsOrganizationWideAsync(AuditPermissions.View, ct))
        {
            return IdentityErrors.AuditOrganizationWideOnly;
        }

        IQueryable<AuditLog> rows = db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Module))
        {
            rows = rows.Where(a => a.Module == query.Module);
        }

        if (!string.IsNullOrWhiteSpace(query.Entity))
        {
            rows = rows.Where(a => a.EntityName == query.Entity);
        }

        if (!string.IsNullOrWhiteSpace(query.EntityId))
        {
            // Also the rows kept under it, whose key starts with its id: the versions of a checklist, the permissions of a role.
            // StartsWith escapes the wildcards of a parameter.
            string under = query.EntityId + ",";
            rows = rows.Where(a => a.EntityId == query.EntityId || a.EntityId!.StartsWith(under));
        }

        if (query.From is { } from)
        {
            rows = rows.Where(a => a.Timestamp >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(a => a.Timestamp < to);
        }

        return await AuditPaging.PageAsync(rows, query.Page, query.PageSize, ct);
    }
}

internal sealed class ListAuditValidator : AbstractValidator<ListAuditQuery>
{
    public ListAuditValidator()
    {
        RuleFor(q => q.Module).MaximumLength(64);
        RuleFor(q => q.Entity).MaximumLength(128);
        RuleFor(q => q.EntityId).MaximumLength(64);
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From < q.To).WithErrorCode("validation.invalid").WithName("to");
    }
}
