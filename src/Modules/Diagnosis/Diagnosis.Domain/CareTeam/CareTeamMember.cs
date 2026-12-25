using SharedKernel;

namespace Diagnosis.Domain.CareTeam;

/// <summary>
/// One time a teacher or specialist was on a student's care team (glossary: Care team member). Kept as history: leaving
/// records who removed them and when, and adding them again is a new row.
/// </summary>
internal sealed class CareTeamMember : IAuditable
{
    private CareTeamMember()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid AddedBy { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }
    public Guid? RemovedBy { get; private set; }

    /// <summary>Null while they are on the care team.</summary>
    public DateTimeOffset? RemovedAt { get; private set; }
    public uint Version { get; private set; }

    public static CareTeamMember Add(Guid studentId, Guid userId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        UserId = userId,
        AddedBy = by,
        AddedAt = now,
    };

    public Result Remove(Guid by, DateTimeOffset now)
    {
        if (RemovedAt is not null)
        {
            return DiagnosisErrors.CareTeamNotMember;
        }

        RemovedBy = by;
        RemovedAt = now;
        return Result.Success();
    }
}
