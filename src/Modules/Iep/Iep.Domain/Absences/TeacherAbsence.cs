using SharedKernel;

namespace Iep.Domain.Absences;

/// <summary>A teacher or a specialist (a user of Identity) is absent in a branch on one day, or on the days from start to end.</summary>
internal sealed class TeacherAbsence : IAuditable
{
    private TeacherAbsence()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid TeacherId { get; private set; }
    public DateOnly StartDate { get; private set; }

    /// <summary>Included; the start date for a single day.</summary>
    public DateOnly EndDate { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    internal static TeacherAbsence Create(Guid branchId, Guid teacherId, DateOnly start, DateOnly end, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        TeacherId = teacherId,
        StartDate = start,
        EndDate = end,
        CreatedAt = now,
        CreatedBy = by,
    };
}
