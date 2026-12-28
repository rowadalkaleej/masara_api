namespace Iep.Contracts;

/// <summary>The conversations that wait too long for a Supervisor. The attention list shows them, and the module that has the conversations implements this
/// interface, so that the IEP does not depend on it. It answers from its own data: whoever asks brings what other modules know, the students and the calendar of the
/// branch. They also decide who may see it: guardians never do.</summary>
public interface IOverdueForSupervisors
{
    /// <summary>The conversations about these students that wait for a Supervisor now, overdue or not.</summary>
    Task<IReadOnlyList<WaitingConversation>> GetWaitingAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);

    /// <summary>Which of these have waited longer than the response time of the school. None when it has none.</summary>
    /// <param name="waiting">Of one branch.</param>
    /// <param name="zone">Of the branch.</param>
    /// <param name="workingDates">The school days of the branch that are not a Day off, from the first day on which one of them waits to today.</param>
    Task<IReadOnlySet<Guid>> GetOverdueAsync(
        IReadOnlyCollection<WaitingConversation> waiting, TimeZoneInfo zone, IReadOnlyCollection<DateOnly> workingDates, CancellationToken ct = default);
}

public sealed record WaitingConversation(Guid ConversationId, Guid StudentId, DateTimeOffset WaitingSince);
