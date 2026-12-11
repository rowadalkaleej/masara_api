using BuildingBlocks.Messaging;

namespace Education.Contracts.Home;

/// <summary>Groups of the current year (not closed) and teachers with an assignment this year, per branch. Each count
/// is filled only where the caller may see it (<c>education.groups.view</c>, <c>education.teachers.view</c>), else null.</summary>
public sealed record HomeBranchTeaching(Guid BranchId, int? Groups, int? Teachers);

/// <summary>The Education part of the signed-in user's home (role dashboards A3).</summary>
public sealed record EducationHome(Guid? AcademicYearId, IReadOnlyList<HomeBranchTeaching> Branches);

public sealed record GetEducationHomeQuery : IQuery<EducationHome>;
