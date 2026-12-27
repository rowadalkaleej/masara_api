using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts.EducationalDiagnoses;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>An IEP for which the caller may see what the catalog offers.</summary>
internal sealed record IepToOffer(Guid StudentId, Guid EducationalDiagnosisId, Guid? AgeRangeId);

/// <summary>What the offers of services, accommodations and session forms have in common.</summary>
internal sealed class CatalogOfferReads(
    IepDbContext db, IepAccess access, ICatalogBasisDirectory basis, IOfferDirectory offer, IPickedEntryDirectory picked)
{
    /// <summary>For who may suggest something for the IEP: they pick from the same offer as a Supervisor.</summary>
    public async Task<Result<IepToOffer>> FindToSuggestAsync(Guid iepId, CancellationToken ct)
    {
        StudentIepRights rights = await access.ToIepAsync(iepId, ct);
        return await FindAsync(iepId, rights, rights.MaySuggest, IepErrors.SuggestCareTeamOnly, ct);
    }

    /// <summary>For who may change the IEP.</summary>
    public async Task<Result<IepToOffer>> FindToChangeAsync(Guid iepId, CancellationToken ct)
    {
        StudentIepRights rights = await access.ToIepAsync(iepId, ct);
        return await FindAsync(iepId, rights, rights.Right == IepRight.Change, IepErrors.IepSupervisorOnly, ct);
    }

    /// <summary>The standard set and what is linked to the student's diagnoses, for every age, the linked ones first.</summary>
    /// <param name="type">A kind of the catalog.</param>
    public async Task<IReadOnlyList<OfferedEntry>> OfAsync(Guid studentId, string type, CancellationToken ct)
    {
        CatalogBasis counts = (await basis.GetAsync([studentId], ct))[studentId];
        return await offer.GetAsync(type, counts.DiagnosisIds, counts.CategoryId, ct: ct);
    }

    /// <summary>The entry when it is offered now, for whatever age; null when it is not. It cannot be deleted before the IEP that has
    /// it is saved, so it is first kept and then read.</summary>
    /// <param name="read">Reads the offer.</param>
    public async Task<T?> PickAsync<T>(Guid id, Func<Task<IReadOnlyList<T>>> read, Func<T, Guid> idOf, CancellationToken ct)
        where T : class
    {
        await picked.KeepAsync([id], ct);
        return (await read()).SingleOrDefault(e => idOf(e) == id);
    }

    public Task<OfferedEntry?> PickAsync(Guid studentId, string type, Guid id, CancellationToken ct) =>
        PickAsync(id, () => OfAsync(studentId, type, ct), e => e.Id, ct);

    /// <summary>Whether an entry with these Age ranges is for that of the IEP. One without any is for every age. An IEP without an Age
    /// range is offered only those.</summary>
    public static bool FitsAgeRange(IReadOnlyList<LinkedAgeRange> ageRanges, Guid? ageRangeId) =>
        ageRanges.Count == 0 || ageRanges.Any(r => r.Id == ageRangeId);

    /// <summary>What fits the Age range of the IEP, and the rest, which "show other ages" shows.</summary>
    public static (IReadOnlyList<TItem> Fitting, IReadOnlyList<TItem> OtherAges) ByAge<T, TItem>(
        IEnumerable<T> offered, Func<T, IReadOnlyList<LinkedAgeRange>> ageRangesOf, Guid? ageRangeId, Func<T, TItem> itemOf)
    {
        ILookup<bool, TItem> byAge = offered.ToLookup(e => FitsAgeRange(ageRangesOf(e), ageRangeId), itemOf);
        return ([.. byAge[true]], [.. byAge[false]]);
    }

    public static IReadOnlyList<IepEntry> ItemsOf(IReadOnlyList<LinkedAgeRange> ageRanges) =>
        [.. ageRanges.Select(r => new IepEntry(r.Id, r.Code, r.NameAr, r.NameEn))];

    private async Task<Result<IepToOffer>> FindAsync(Guid iepId, StudentIepRights rights, bool may, Error refusal, CancellationToken ct) =>
        may ? await db.Ieps.Where(i => i.Id == iepId).Select(i => new IepToOffer(i.StudentId, i.EducationalDiagnosisId, i.AgeRangeId)).SingleAsync(ct)
            : rights.Right == IepRight.None ? IepErrors.IepNotFound : refusal;
}
