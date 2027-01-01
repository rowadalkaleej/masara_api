using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Students.Contracts.Erasure;

/// <summary>While it stands, nothing erases the student.</summary>
/// <param name="Reason"><c>CourtCase</c> or <c>Complaint</c>.</param>
[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record PlaceErasureHoldCommand(Guid StudentId, string? Reason, string? Note) : ICommand<ErasureHoldItem>;

[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record LiftErasureHoldCommand(Guid StudentId) : ICommand;

/// <summary>The holds that stand, of all students or of one.</summary>
[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record ListErasureHoldsQuery(Guid? StudentId) : IQuery<IReadOnlyList<ErasureHoldItem>>;

public sealed record ErasureHoldItem(
    Guid Id, Guid StudentId, string StudentNameAr, string? StudentNameEn, string StudentNumber, Guid BranchId, string StudentStatus,
    string Reason, string? Note, DateTimeOffset PlacedAt, string? PlacedByName, string? PlacedByNameEn);
