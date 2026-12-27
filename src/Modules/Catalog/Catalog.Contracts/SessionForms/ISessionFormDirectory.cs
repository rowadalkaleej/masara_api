namespace Catalog.Contracts.SessionForms;

/// <param name="IsLinked">Linked to one of the diagnoses, to a category or to one of the disciplines. False when only the standard set
/// has it, and for the shared default form.</param>
public sealed record FittingSessionForm(SessionForm Form, bool IsLinked);

/// <summary>The session forms for the module that attaches them to an IEP.</summary>
public interface ISessionFormDirectory
{
    /// <summary>What <see cref="ListFittingSessionFormsQuery"/> gives, in the same order.</summary>
    Task<IReadOnlyList<FittingSessionForm>> GetFittingAsync(
        IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, IReadOnlyCollection<Guid> disciplineIds, CancellationToken ct = default);
}
