namespace Iep.Contracts;

/// <summary>The conversations about published progress reports. The report links to its own, and the module that has the conversations implements this
/// interface, so that the IEP does not depend on it. It answers from its own data.</summary>
public interface IReportDiscussions
{
    /// <summary>By report, the id of its conversation. A report without one, or whose conversation was hidden, is left out. Whoever asks decides who may see
    /// it.</summary>
    /// <param name="reportIds">Of the first versions: a report has one conversation for all of them.</param>
    Task<IReadOnlyDictionary<Guid, Guid>> GetAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default);
}
