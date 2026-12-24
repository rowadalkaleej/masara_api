using SharedKernel;

namespace Diagnosis.Domain.Referrals;

internal enum ReferralState
{
    Submitted,
    Accepted,
    Declined,
}

/// <summary>
/// A staff member's request that a student be assessed, with a short report of what they observed (glossary: Referral,
/// الإحالة). A Supervisor decides it once; it is never deleted. It keeps no branch: the student's branch now decides
/// which Supervisors see it.
/// </summary>
internal sealed class Referral : IAuditable
{
    public const int ReportMaxLength = 4000;
    public const int ReasonMaxLength = 1000;

    private Referral()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }

    /// <summary>What was observed about the child: for the sender and the Supervisors, not for readers of the audit log.</summary>
    [AuditIgnore]
    public string Report { get; private set; } = string.Empty;
    public ReferralState State { get; private set; }
    public Guid SentBy { get; private set; }
    public DateTimeOffset SentAt { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }

    [AuditIgnore]
    public string? DeclineReason { get; private set; }

    public uint Version { get; private set; }

    public static Referral Send(Guid studentId, string report, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        Report = report.Trim(),
        State = ReferralState.Submitted,
        SentBy = by,
        SentAt = now,
    };

    public Result Accept(Guid by, DateTimeOffset now) => Decide(ReferralState.Accepted, null, by, now);

    public Result Decline(string reason, Guid by, DateTimeOffset now) => Decide(ReferralState.Declined, reason.Trim(), by, now);

    private Result Decide(ReferralState state, string? reason, Guid by, DateTimeOffset now)
    {
        if (State != ReferralState.Submitted)
        {
            return DiagnosisErrors.ReferralDecided;
        }

        State = state;
        DeclineReason = reason;
        DecidedBy = by;
        DecidedAt = now;
        return Result.Success();
    }
}