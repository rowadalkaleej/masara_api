namespace Diagnosis.Contracts.Sections;

/// <summary>The session results that stand beside the skill items of a re-diagnosis, for information. The module that has the sessions implements this interface, so
/// that the diagnosis does not depend on it. It answers from its own data. Whoever asks decides who may see it: guardians never do.</summary>
public interface ISessionResultsOfItems
{
    /// <summary>By skill item, the results of the objective that is linked to it on the student's Active IEP, or on the last one that ended while there is no
    /// Active one. An item without an objective there, or whose objective has no result that counts, is absent.</summary>
    Task<IReadOnlyDictionary<Guid, LinkedSessionResults>> GetAsync(Guid studentId, IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct = default);
}

/// <summary>The latest session results of an objective: for information, they count for nothing in the diagnosis.</summary>
/// <param name="PerformanceAr">What the student does, in the words of the objective. It can be written in one language only.</param>
/// <param name="MeasurementType"><c>Rating</c>, <c>Quantity</c> or <c>PercentCorrect</c>. All results are in it.</param>
/// <param name="Unit">Only of a quantity.</param>
/// <param name="Results">Three at most, the latest one last.</param>
public sealed record LinkedSessionResults(
    string? PerformanceAr, string? PerformanceEn, string MeasurementType, UnitName? Unit, IReadOnlyList<LinkedSessionResult> Results);

/// <param name="Date">The day on which the session was held.</param>
public sealed record LinkedSessionResult(DateOnly Date, decimal Value);
