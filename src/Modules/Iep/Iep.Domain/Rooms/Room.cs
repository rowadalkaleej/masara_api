using SharedKernel;

namespace Iep.Domain.Rooms;

/// <summary>A Room of a branch: a name and an active mark. Deactivated, never deleted, so what used it still shows it; it can
/// be activated again.</summary>
internal sealed class Room : IAuditable
{
    public const int NameMaxLength = 100;

    private Room()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    internal static Room Create(Guid branchId, string name, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        Name = name.Trim(),
        IsActive = true,
        CreatedAt = now,
        CreatedBy = by,
    };

    internal void Rename(string name) => Name = name.Trim();

    internal void Deactivate() => IsActive = false;

    internal void Activate() => IsActive = true;
}
