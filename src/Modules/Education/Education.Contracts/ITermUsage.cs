namespace Education.Contracts;

/// <summary>
/// Tells Education whether another module's rows refer to a term. There are no foreign keys across schemas, so Education asks
/// before it deletes a term, changes its type or moves it past another one. It asks while it holds the lock of the year: a module that saves a term id calls
/// <see cref="IEducationDirectory.KeepYearAsync"/> first. Implemented by the module that keeps enrolments and scores
/// (Students); Education works without one.
/// </summary>
public interface ITermUsage
{
    Task<bool> IsUsedAsync(Guid termId, CancellationToken ct = default);
}
