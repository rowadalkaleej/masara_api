using BuildingBlocks.Messaging;

namespace Students.Contracts.Lists;

/// <summary>A country (nationality and birth country, S17).</summary>
public sealed record NationalityItem(Guid Id, string Code, string NameAr, string NameEn);

public sealed record ListNationalitiesQuery : IQuery<IReadOnlyList<NationalityItem>>;

public sealed record EducationLevelItem(Guid Id, string Code, string NameAr, string NameEn);

public sealed record ListEducationLevelsQuery : IQuery<IReadOnlyList<EducationLevelItem>>;
