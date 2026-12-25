namespace Catalog.Contracts.Offer;

/// <summary>For a module that stores the ids of entries it picked from the offer (<see cref="GetOfferQuery"/>).</summary>
public interface IPickedEntryDirectory
{
    /// <summary>Those of <paramref name="ids"/> that still exist. They cannot be deleted until the transaction of the calling
    /// command ends, so the caller can store them.</summary>
    Task<IReadOnlySet<Guid>> KeepAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}
