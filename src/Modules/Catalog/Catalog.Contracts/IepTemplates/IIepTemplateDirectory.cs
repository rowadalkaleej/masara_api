using Catalog.Contracts.AgeRanges;

namespace Catalog.Contracts.IepTemplates;

/// <summary>What an IEP starts from, for the module that keeps the IEPs.</summary>
public interface IIepTemplateDirectory
{
    /// <summary>What <see cref="GetStartingIepTemplateQuery"/> gives, for each of these ages in whole months.</summary>
    Task<IReadOnlyDictionary<int, StartingIepTemplate>> GetStartingAsync(IReadOnlyCollection<int> agesInMonths, CancellationToken ct = default);

    /// <summary>What <see cref="ListOfferedIepTemplatesQuery"/> gives.</summary>
    Task<IReadOnlyList<IepTemplate>> GetOfferedAsync(CancellationToken ct = default);

    /// <summary>The active Age ranges, from the youngest: those an IEP can be given.</summary>
    Task<IReadOnlyList<LinkedAgeRange>> GetAgeRangesAsync(CancellationToken ct = default);
}
