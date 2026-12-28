using Iep.Domain.Ieps;
using Iep.Domain.Sessions;

namespace Iep.Domain.Erasure;

/// <summary>
/// What stays of an IEP for analysis when its student is erased (masara_docs, ADR 1): which goals and objectives it had, and the results. No texts, no staff
/// and no days: a month at most. The ids are random and lead to no IEP. The rows never change.
/// </summary>
internal sealed class AnonymousIep
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>The anonymous student of the Students module.</summary>
    public Guid AnonymousStudentId { get; init; }
    public IepStatus Status { get; init; }

    /// <summary>The first day of the month, like every month here.</summary>
    public DateOnly? StartMonth { get; init; }
    public DateOnly? EndMonth { get; init; }

    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);
}

internal sealed class AnonymousGoal
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid AnonymousIepId { get; init; }
    public Guid DomainId { get; init; }
    public Guid? SubjectId { get; init; }
}

/// <summary>An objective that was worked on: never a Pending one.</summary>
internal sealed class AnonymousObjective
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid AnonymousGoalId { get; init; }

    /// <summary>Null for one in somebody's own words, which are gone, and when it would tell of a diagnosis that is too rare.</summary>
    public Guid? CatalogObjectiveId { get; init; }
    public IepObjectiveStatus Status { get; init; }
    public MeasurementType MeasurementType { get; init; }
    public decimal? Baseline { get; init; }
    public decimal? Target { get; init; }
    public int? MinimumAttempts { get; init; }
    public int MasterySessions { get; init; }
    public bool MasteryConsecutive { get; init; }
}

/// <summary>The result of an objective in a Complete session. No other one counts.</summary>
internal sealed class AnonymousSessionResult
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid AnonymousObjectiveId { get; init; }
    public Guid ServiceId { get; init; }
    public DateOnly? Month { get; init; }
    public int? Score { get; init; }
    public decimal? Quantity { get; init; }
    public int? Correct { get; init; }
    public int? Attempts { get; init; }
    public HelpGiven? HelpGiven { get; init; }

    /// <summary>It says whether a Mastered objective still held, and counts neither toward mastery nor in the progress.</summary>
    public bool IsFollowUpCheck { get; init; }
}

/// <summary>The medical support of an IEP that is gone. It is part of the medical records, which stay longer than the rest, and names the student for as
/// long.</summary>
internal sealed class KeptMedicalSupport
{
    public Guid Id { get; init; }
    public Guid StudentId { get; init; }
    /// <summary>In which the IEP began. Its dates would lead from here to the anonymous IEP.</summary>
    public int? Year { get; init; }
    public string? StaffNote { get; init; }
    public string? Medications { get; init; }
}
