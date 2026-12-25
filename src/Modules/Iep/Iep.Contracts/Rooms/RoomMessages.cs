using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Iep.Contracts.Rooms;

public sealed record RoomItem(Guid Id, string Name, bool IsActive, uint Version);

/// <summary>Every Room of the branch, active or not, by name.</summary>
[RequiresPermission(IepPermissions.RoomsManage)]
public sealed record ListRoomsQuery(Guid BranchId) : IQuery<IReadOnlyList<RoomItem>>, IBranchScoped;

/// <summary>The Rooms to choose from: the active ones.</summary>
[RequiresPermission(IepPermissions.RoomsManage)]
public sealed record RoomLookupQuery(Guid BranchId) : IQuery<IReadOnlyList<RoomSummary>>, IBranchScoped;

/// <summary>A Room by id, also after it was deactivated.</summary>
[RequiresPermission(IepPermissions.RoomsManage)]
public sealed record GetRoomQuery(Guid BranchId, Guid Id) : IQuery<RoomItem>, IBranchScoped;

[RequiresPermission(IepPermissions.RoomsManage)]
public sealed record AddRoomCommand(Guid BranchId, string? Name) : ICommand<RoomItem>, IRequiresActiveBranch;

[RequiresPermission(IepPermissions.RoomsManage)]
public sealed record RenameRoomCommand(Guid BranchId, Guid Id, string? Name, uint? ExpectedVersion) : ICommand<RoomItem>, IRequiresActiveBranch;

/// <summary>The Room is no longer offered, stays readable and keeps its name: a Room is never deleted.</summary>
[RequiresPermission(IepPermissions.RoomsManage)]
public sealed record DeactivateRoomCommand(Guid BranchId, Guid Id) : ICommand, IRequiresActiveBranch;

/// <summary>The Room is offered again. Its name was kept for it, so this never clashes.</summary>
[RequiresPermission(IepPermissions.RoomsManage)]
public sealed record ActivateRoomCommand(Guid BranchId, Guid Id) : ICommand, IRequiresActiveBranch;
