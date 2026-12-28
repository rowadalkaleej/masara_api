using BuildingBlocks.Messaging;

namespace Education.Contracts.Home;

/// <summary>Groups of the current year (not closed) and teachers with an assignment this year, per branch. Each count
/// is filled only where the caller may see it (<c>education.groups.view</c>, <c>education.teachers.view</c>), else null.</summary>
public sealed record HomeBranchTeaching(Guid BranchId, int? Groups, int? Teachers);

/// <summary>How many teachers and specialists of a branch have no Specialization set, whatever the academic year.</summary>
public sealed record HomeWithoutSpecialization(Guid BranchId, int Count);

/// <summary>The Education part of the signed-in user's home (role dashboards A3). <see cref="WithoutSpecialization"/> is for an Academic
/// Coordinator, about their own branches, and empty for everyone else; a branch where nobody is without one is left out.</summary>
public sealed record EducationHome(
    Guid? AcademicYearId, IReadOnlyList<HomeBranchTeaching> Branches, IReadOnlyList<HomeWithoutSpecialization> WithoutSpecialization);

public sealed record GetEducationHomeQuery : IQuery<EducationHome>;
