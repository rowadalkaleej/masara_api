namespace Iep.Contracts;

/// <summary>The conversations in which guardians ask for a progress report. The module that has the conversations implements this interface, so that the IEP
/// does not depend on it. It answers from its own data.</summary>
public interface IReportRequests
{
    /// <summary>By request, the id of the student whom it is about now. What is no request, or was hidden, is left out. Whoever asks decides who may see
    /// it.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> GetStudentsAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken ct = default);
}
