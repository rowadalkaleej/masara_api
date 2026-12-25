using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Catalog.Contracts;
using Catalog.Contracts.Services;
using Catalog.Domain;
using Catalog.Domain.Services;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Catalog.Application.Features.Services;

internal sealed class ListBranchServicesHandler(CatalogDbContext db, IDefinitionDirectory directory)
    : IQueryHandler<ListBranchServicesQuery, IReadOnlyList<BranchServiceItem>>
{
    public async Task<Result<IReadOnlyList<BranchServiceItem>>> HandleAsync(ListBranchServicesQuery query, CancellationToken ct = default)
    {
        IQueryable<BranchService> rows = db.BranchServices.AsNoTracking().Where(s => s.BranchId == query.BranchId);
        if (query.Kind is { } k)
        {
            if (!Enum.TryParse(k, true, out ServiceKind kind))
            {
                return new ValidationError([new("kind", "validation.invalid", "Unknown kind.")]);
            }

            rows = rows.Where(s => s.Kind == kind);
        }

        return Result.Success(await BranchServices.MapAsync(directory, await rows.OrderBy(s => s.Kind).ToListAsync(ct), ct));
    }
}

internal sealed class SetBranchServiceHandler(CatalogDbContext db, IDefinitionDirectory directory, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<SetBranchServiceCommand, BranchServiceItem>
{
    public async Task<Result<BranchServiceItem>> HandleAsync(SetBranchServiceCommand command, CancellationToken ct = default)
    {
        BranchServiceInput input = command.Input;
        List<FieldError> errors = [];
        if (!Enum.TryParse(input.Kind, true, out ServiceKind kind))
        {
            errors.Add(new("kind", "validation.invalid", "Unknown kind."));
        }

        ServiceStatus status = ServiceStatus.Available;
        if (input.Status is { } s && !Enum.TryParse(s, true, out status))
        {
            errors.Add(new("status", "validation.invalid", "Available, TemporarilyUnavailable or Discontinued."));
        }

        if (input.NoteAr is { Length: > 500 } || input.NoteEn is { Length: > 500 })
        {
            errors.Add(new("note", "validation.too_long", "At most 500 characters."));
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        await db.KeepDefinitionsAsync([input.DefinitionId], ct);
        DefinitionSummary? definition = await directory.GetAsync(input.DefinitionId, ct);
        if (definition is null || definition.Type != BranchServices.TypeOf(kind))
        {
            return CatalogErrors.ServiceDefinitionInvalid;
        }

        BranchService? row = await db.BranchServices.FirstOrDefaultAsync(x => x.BranchId == command.BranchId && x.Kind == kind && x.DefinitionId == input.DefinitionId, ct);
        if (!definition.IsEffectivelyActive && status != ServiceStatus.Discontinued && (row is null || row.Status == ServiceStatus.Discontinued))
        {
            return CatalogErrors.ServiceDefinitionInactive;
        }

        if (row is null)
        {
            row = BranchService.Create(command.BranchId, kind, input.DefinitionId);
            db.BranchServices.Add(row);
        }

        row.Set(status, input.UnavailableUntil, input.NoteAr, input.NoteEn, clock.GetUtcNow(), user.UserId);
        await db.SaveChangesAsync(ct);
        return (await BranchServices.MapAsync(directory, [row], ct))[0];
    }
}

internal sealed class GetBranchServicesMatrixHandler(CatalogDbContext db, IScopeContext scope, IBranchDirectory branches)
    : IQueryHandler<GetBranchServicesMatrixQuery, ServiceMatrix>
{
    public async Task<Result<ServiceMatrix>> HandleAsync(GetBranchServicesMatrixQuery query, CancellationToken ct = default)
    {
        if (!Enum.TryParse(query.Kind, true, out ServiceKind kind))
        {
            return new ValidationError([new("kind", "validation.invalid", "Unknown kind.")]);
        }

        IReadOnlySet<Guid> visible = await scope.GetAccessibleBranchIdsAsync(CatalogPermissions.BranchServicesView, ct);
        IReadOnlySet<Guid> manageable = await scope.GetAccessibleBranchIdsAsync(CatalogPermissions.BranchServicesManage, ct);
        List<BranchSummary> all = [.. (await branches.GetAllAsync(ct)).Where(b => visible.Contains(b.Id)).OrderBy(b => b.Code)];
        Guid[] ids = [.. all.Select(b => b.Id)];
        List<BranchService> rows = await db.BranchServices.AsNoTracking().Where(s => ids.Contains(s.BranchId) && s.Kind == kind).ToListAsync(ct);
        return new ServiceMatrix(kind.ToString(),
            [.. all.Select(b => new ServiceMatrixBranch(b.Id, b.Code, b.NameAr, b.NameEn, b.IsActive, manageable.Contains(b.Id)))],
            [.. rows.Select(r => new ServiceMatrixCell(r.BranchId, r.DefinitionId, r.Status.ToString(), r.UnavailableUntil))]);
    }
}

internal static class BranchServices
{
    public static string TypeOf(ServiceKind kind) => kind switch
    {
        ServiceKind.AssessmentType => CatalogDefinitions.AssessmentType,
        ServiceKind.PlanType => CatalogDefinitions.PlanType,
        ServiceKind.Service => CatalogDefinitions.Service,
        ServiceKind.Specialization => CatalogDefinitions.Specialization,
        ServiceKind.AssistiveToolCategory => CatalogDefinitions.AssistiveToolCategory,
        _ => CatalogDefinitions.AssistiveTool,
    };

    public static async Task<IReadOnlyList<BranchServiceItem>> MapAsync(IDefinitionDirectory directory, IReadOnlyList<BranchService> rows, CancellationToken ct)
    {
        IReadOnlyList<DefinitionSummary> definitions = await directory.GetManyAsync(rows.Select(r => r.DefinitionId), ct);
        return
        [
            .. rows.Select(s => new BranchServiceItem(s.Id, s.BranchId, s.Kind.ToString(), s.DefinitionId, s.Status.ToString(), s.UnavailableUntil,
                s.NoteAr, s.NoteEn, definitions.FirstOrDefault(d => d.Id == s.DefinitionId)?.IsEffectivelyActive == true, s.UpdatedAt, s.Version)),
        ];
    }
}
