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

internal sealed class ActivateRoomHandler(IepDbContext db) : ICommandHandler<ActivateRoomCommand>
{
    public async Task<Result> HandleAsync(ActivateRoomCommand command, CancellationToken ct = default)
    {
        if (await db.Rooms.FirstOrDefaultAsync(r => r.Id == command.Id && r.BranchId == command.BranchId, ct) is not { } room)
        {
            return IepErrors.RoomNotFound;
        }

        room.Activate();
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

    /// <summary>Two Rooms of a branch do not share a name, or nobody could tell them apart. A deactivated Room keeps its name,
    /// so it can always be activated again.</summary>
    public static async Task<Result<RoomItem>> SaveAsync(IepDbContext db, Room room, CancellationToken ct)
    {
        if (await NameTakenAsync(db, room, ct) is { } taken)
        {
            return taken;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another request took the name in between. No holder now: it was given up again since.
            return await NameTakenAsync(db, room, ct) ?? IepErrors.RoomNameTaken;
        }

        return Item(room);
    }

    /// <summary>Asks the database only, as the context may still track <paramref name="room"/> with a refused name.</summary>
    private static async Task<Error?> NameTakenAsync(IepDbContext db, Room room, CancellationToken ct)
    {
        string name = Like.Escape(room.Name);
        var holder = await db.Rooms.AsNoTracking()
            .Where(r => r.BranchId == room.BranchId && r.Id != room.Id && EF.Functions.ILike(r.Name, name, Like.EscapeCharacter))
            .Select(r => new { r.Id, r.Name, r.IsActive }).FirstOrDefaultAsync(ct);
        return holder switch
        {
            null => null,
            { IsActive: true } => IepErrors.RoomNameTaken,
            _ => IepErrors.RoomNameTakenInactive(holder.Id, holder.Name),
        };
    }

    public static RoomItem Item(Room r) => new(r.Id, r.Name, r.IsActive, r.Version);
}
