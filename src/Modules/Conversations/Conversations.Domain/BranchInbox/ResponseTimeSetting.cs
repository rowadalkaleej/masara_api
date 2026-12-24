using SharedKernel;

namespace Conversations.Domain.BranchInbox;

/// <summary>How long a conversation may wait for a Supervisor: one number for the whole school, in one row. Without the row
/// it is what is suggested. In the shared audit trail, since any Supervisor may change it.</summary>
internal sealed class ResponseTimeSetting : IAuditable
{
    public const int SuggestedWorkingDays = 2;

    private const short OnlyId = 1;

    private ResponseTimeSetting()
    {
    }

    public short Id { get; private set; }

    /// <summary>Null when it was left empty: no conversation becomes overdue.</summary>
    public int? WorkingDays { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>; 0 before the first save.</summary>
    public uint Version { get; private set; }

    public static ResponseTimeSetting Default() => new() { Id = OnlyId, WorkingDays = SuggestedWorkingDays };

    public void Set(int? workingDays) => WorkingDays = workingDays;
}
