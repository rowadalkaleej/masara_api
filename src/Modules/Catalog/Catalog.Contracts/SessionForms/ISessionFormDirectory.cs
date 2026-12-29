namespace Catalog.Contracts.SessionForms;

/// <param name="IsLinked">Linked to one of the diagnoses, to a category or to one of the disciplines. False when only the standard set
/// has it, and for the shared default form.</param>
public sealed record FittingSessionForm(SessionForm Form, bool IsLinked);

/// <summary>A session form as an IEP has it.</summary>
/// <param name="VersionNumber">The version that the IEP holds. Null while it holds none and asks the latest.</param>
public sealed record HeldSessionForm(Guid SessionFormId, int? VersionNumber);

/// <summary>The session forms for the module that attaches them to an IEP. It never gives a Draft.</summary>
public interface ISessionFormDirectory
{
    /// <summary>What <see cref="ListFittingSessionFormsQuery"/> gives, in the same order.</summary>
    Task<IReadOnlyList<FittingSessionForm>> GetFittingAsync(
        IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, IReadOnlyCollection<Guid> disciplineIds, CancellationToken ct = default);

    /// <summary>What an IEP asks of each form that it has, also of one that is no longer active: the version that it holds, or the latest
    /// one that reaches the running IEPs when that is higher. A form that does not exist or was never published is left out.</summary>
    Task<IReadOnlyDictionary<HeldSessionForm, SessionForm>> GetManyAsync(IReadOnlyCollection<HeldSessionForm> held, CancellationToken ct = default);
}
