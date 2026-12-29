namespace Catalog.Contracts.SessionForms;

/// <summary>Tells the Catalog how many running IEPs have a session form, for whoever decides whether a version reaches them.
/// Implemented by the module that keeps the IEPs (Iep); the Catalog works without one.</summary>
public interface ISessionFormUsage
{
    Task<int> CountRunningIepsAsync(Guid sessionFormId, CancellationToken ct = default);
}
