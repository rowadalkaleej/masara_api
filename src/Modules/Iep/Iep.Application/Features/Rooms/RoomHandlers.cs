using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Iep.Contracts;
using Iep.Contracts.Rooms;
using Iep.Domain;
using Iep.Domain.Rooms;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Iep.Application.Features.Rooms;

internal sealed class ListRoomsHandler(IepDbContext db) : IQueryHandler<ListRoomsQuery, IReadOnlyList<RoomItem>>
{
    public async Task<Result<IReadOnlyList<RoomItem>>> HandleAsync(ListRoomsQuery query, CancellationToken ct = default) =>
        await db.Rooms.AsNoTracking().Where(r => r.BranchId == query.BranchId)
            .OrderBy(r => r.Name).ThenBy(r => r.Id)
            .Select(r => new RoomItem(r.Id, r.Name, r.IsActive, r.Version)).ToListAsync(ct);
}

internal sealed class RoomLookupHandler(IBranchResources resources) : IQueryHandler<RoomLookupQuery, IReadOnlyList<RoomSummary>>
{
    public async Task<Result<IReadOnlyList<RoomSummary>>> HandleAsync(RoomLookupQuery query, CancellationToken ct = default) =>
        Result.Success(await resources.GetActiveRoomsAsync(query.BranchId, ct));
}

internal sealed class GetRoomHandler(IepDbContext db) : IQueryHandler<GetRoomQuery, RoomItem>
{
    public async Task<Result<RoomItem>> HandleAsync(GetRoomQuery query, CancellationToken ct = default) =>
        await db.Rooms.AsNoTracking().Where(r => r.Id == query.Id && r.BranchId == query.BranchId)
            .Select(r => new RoomItem(r.Id, r.Name, r.IsActive, r.Version)).FirstOrDefaultAsync(ct) is { } room
            ? room
            : IepErrors.RoomNotFound;
}

internal sealed class AddRoomHandler(IepDbContext db, ICurrentUser user, TimeProvider clock) : ICommandHandler<AddRoomCommand, RoomItem>
{
    public async Task<Result<RoomItem>> HandleAsync(AddRoomCommand command, CancellationToken ct = default)
    {
        if (RoomWrites.NameInvalid(command.Name) is { } invalid)
        {
            return invalid;
        }

        var room = Room.Create(command.BranchId, command.Name!, clock.GetUtcNow(), user.UserId);
        db.Rooms.Add(room);
        return await RoomWrites.SaveAsync(db, room, ct);
    }
}

internal sealed class RenameRoomHandler(IepDbContext db) : ICommandHandler<RenameRoomCommand, RoomItem>
{
    public async Task<Result<RoomItem>> HandleAsync(RenameRoomCommand command, CancellationToken ct = default)
    {
        if (await db.Rooms.FirstOrDefaultAsync(r => r.Id == command.Id && r.BranchId == command.BranchId, ct) is not { } room)
        {
            return IepErrors.RoomNotFound;
        }

        if (command.ExpectedVersion is { } v && v != room.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (RoomWrites.NameInvalid(command.Name) is { } invalid)
        {
            return invalid;
        }

        room.Rename(command.Name!);
        return await RoomWrites.SaveAsync(db, room, ct);
    }
}

internal sealed class DeactivateRoomHandler(IepDbContext db) : ICommandHandler<DeactivateRoomCommand>
{
    public async Task<Result> HandleAsync(DeactivateRoomCommand command, CancellationToken ct = default)
    {
        if (await db.Rooms.FirstOrDefaultAsync(r => r.Id == command.Id && r.BranchId == command.BranchId, ct) is not { } room)
        {
            return IepErrors.RoomNotFound;
        }

        room.Deactivate();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class RoomWrites
{
    public static ValidationError? NameInvalid(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return new ValidationError([new("name", "validation.required", "This field is required.")]);
        }

        return name.Trim().Length > Room.NameMaxLength
            ? new ValidationError([new("name", "validation.too_long", $"At most {Room.NameMaxLength} characters.")])
            : null;
    }

    /// <summary>Two active Rooms of a branch do not share a name, or nobody could tell them apart when choosing. A
    /// deactivated Room keeps its name and leaves it free.</summary>
    public static async Task<Result<RoomItem>> SaveAsync(IepDbContext db, Room room, CancellationToken ct)
    {
        string name = Like.Escape(room.Name);
        if (room.IsActive && await db.Rooms.AnyAsync(
            r => r.BranchId == room.BranchId && r.Id != room.Id && r.IsActive && EF.Functions.ILike(r.Name, name, Like.EscapeCharacter), ct))
        {
            return IepErrors.RoomNameTaken;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return IepErrors.RoomNameTaken;
        }

        return Item(room);
    }

    public static RoomItem Item(Room r) => new(r.Id, r.Name, r.IsActive, r.Version);
}
