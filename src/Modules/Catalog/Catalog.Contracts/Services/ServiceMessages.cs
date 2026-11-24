using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Catalog.Contracts.Services;

[RequiresPermission(CatalogPermissions.BranchServicesView)]
public sealed record ListBranchServicesQuery(Guid BranchId, string? Kind) : IQuery<IReadOnlyList<BranchServiceItem>>, IBranchScoped;

public sealed record BranchServiceItem(
    Guid Id, Guid BranchId, string Kind, Guid DefinitionId, string Status, DateOnly? UnavailableUntil, string? NoteAr, string? NoteEn,
    bool DefinitionActive, DateTimeOffset UpdatedAt, uint Version);

/// <summary>Adds or changes one service selection (FR-SEC-150).</summary>
[RequiresPermission(CatalogPermissions.BranchServicesManage)]
public sealed record SetBranchServiceCommand(Guid BranchId, BranchServiceInput Input) : ICommand<BranchServiceItem>, IBranchScoped;

public sealed record BranchServiceInput(string? Kind, Guid DefinitionId, string? Status, DateOnly? UnavailableUntil, string? NoteAr, string? NoteEn);

/// <summary>Branches × definitions of one kind, for the branches the caller may view.</summary>
public sealed record GetBranchServicesMatrixQuery(string Kind) : IQuery<ServiceMatrix>;

public sealed record ServiceMatrix(string Kind, IReadOnlyList<ServiceMatrixBranch> Branches, IReadOnlyList<ServiceMatrixCell> Cells);

public sealed record ServiceMatrixBranch(Guid Id, string Code, string NameAr, string NameEn, bool IsActive, bool CanManage);

public sealed record ServiceMatrixCell(Guid BranchId, Guid DefinitionId, string Status, DateOnly? UnavailableUntil);

/// <summary>
/// Which specialized services a branch offers (FR-SEC-151). An unavailable or missing service must never block
/// recording a student's need (v2:BR-030): callers show it, they do not refuse.
/// </summary>
public interface IBranchServiceDirectory
{
    /// <summary><c>Available</c>, <c>TemporarilyUnavailable</c>, <c>Discontinued</c>, or null when never selected.</summary>
    Task<string?> GetAvailabilityAsync(Guid branchId, string kind, Guid definitionId, CancellationToken ct = default);

    Task<IReadOnlyList<Guid>> GetAvailableAsync(Guid branchId, string kind, CancellationToken ct = default);
}

/// <summary>Result states of later modules (FR-SEC-091): only <see cref="Assessed"/> carries a scale value, so Not
/// Assessed is never a zero.</summary>
public enum ResultState
{
    Assessed = 0,
    NotAssessed = 1,
    NotApplicable = 2,
}
