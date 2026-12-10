namespace Catalog.Contracts;

/// <summary>A skill as other modules read it: the Diagnosis module's metrics are Catalog skills (diagnosis plan R4).
/// <see cref="DomainId"/> is the developmental domain at the root of the skill's category tree.</summary>
public sealed record CatalogSkill(
    Guid Id, string Code, string NameAr, string NameEn, string? ObservableBehaviorAr, string? ObservableBehaviorEn,
    Guid CategoryId, string CategoryNameAr, string CategoryNameEn, Guid? DomainId, string? DomainCode, string? DomainNameAr, string? DomainNameEn,
    int Revision, bool IsActive);

/// <summary>A level of an evaluation scale, ordered by <see cref="Value"/>.</summary>
public sealed record CatalogScaleLevel(int Value, string Code, string NameAr, string NameEn, bool MeetsMastery);

public sealed record CatalogScale(Guid Id, string Code, string NameAr, string NameEn, int Revision, bool IsActive, IReadOnlyList<CatalogScaleLevel> Levels);

public sealed record CatalogNamed(Guid Id, string Code, string NameAr, string NameEn, bool IsActive);

/// <summary>Reads Catalog skills, skill categories, domains and evaluation scales by id or code, with the current
/// revision, for the Diagnosis module (diagnosis plan A0). Inactive rows are returned with <c>IsActive</c> false.</summary>
public interface ICatalogReader
{
    Task<IReadOnlyList<CatalogSkill>> GetSkillsAsync(IEnumerable<Guid> ids, CancellationToken ct = default);

    Task<IReadOnlyList<CatalogSkill>> SearchSkillsAsync(string? search, Guid? domainId, int limit, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, Guid>> GetSkillIdsByCodeAsync(IEnumerable<string> codes, CancellationToken ct = default);

    Task<IReadOnlyList<CatalogScale>> GetScalesAsync(IEnumerable<Guid> ids, CancellationToken ct = default);

    Task<IReadOnlyList<CatalogScale>> ListScalesAsync(CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, Guid>> GetScaleIdsByCodeAsync(IEnumerable<string> codes, CancellationToken ct = default);

    Task<IReadOnlyList<CatalogNamed>> GetDomainsAsync(CancellationToken ct = default);

    /// <summary>Skill categories (headings) of a domain, or all when <paramref name="domainId"/> is null.</summary>
    Task<IReadOnlyList<CatalogNamed>> GetSkillCategoriesAsync(Guid? domainId, CancellationToken ct = default);
}
