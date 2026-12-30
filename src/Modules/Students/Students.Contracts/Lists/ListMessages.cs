using BuildingBlocks.Messaging;

namespace Students.Contracts.Lists;

/// <summary>A country (nationality and birth country, S17).</summary>
public sealed record NationalityItem(Guid Id, string Code, string NameAr, string NameEn);

public sealed record ListNationalitiesQuery : IQuery<IReadOnlyList<NationalityItem>>;

public sealed record EducationLevelItem(Guid Id, string Code, string NameAr, string NameEn);

public sealed record ListEducationLevelsQuery : IQuery<IReadOnlyList<EducationLevelItem>>;

/// <summary>The names of nationalities and education levels by their ids, inactive ones too. What is not in these lists is left out.</summary>
public sealed record NameListEntriesQuery(IReadOnlyList<Guid> Ids) : IQuery<IReadOnlyList<ListEntryName>>;

public sealed record ListEntryName(Guid Id, string NameAr, string NameEn);

/// <summary>A mastery level of layout C, from <c>MinPercent</c> up to the next level.</summary>
public sealed record MasteryLevelItem(Guid Id, string Code, string NameAr, string NameEn, decimal MinPercent);

public sealed record ListMasteryLevelsQuery : IQuery<IReadOnlyList<MasteryLevelItem>>;

/// <summary>A general grade of the certificate by year average, with the points of layout A.</summary>
public sealed record GeneralGradeItem(Guid Id, string Code, string NameAr, string NameEn, decimal MinPercent, decimal Points);

public sealed record ListGeneralGradesQuery : IQuery<IReadOnlyList<GeneralGradeItem>>;
