using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Diagnosis.Contracts.MedicalDiagnoses;

namespace Diagnosis.Contracts.CareTeam;

/// <param name="IsOutsideSpecialization">None of their specializations is among the required ones now. False for everyone
/// while nothing is required.</param>
public sealed record CareTeamMemberItem(
    DiagnosisActor User, IReadOnlyList<CatalogName> Specializations, bool IsOutsideSpecialization, DiagnosisActor AddedBy, DateTimeOffset AddedAt);

/// <param name="IsCovered">A member who works in the student's branch now holds it. When nobody does it is a warning: it
/// blocks nothing.</param>
public sealed record RequiredSpecialization(CatalogName Specialization, bool IsCovered);

/// <summary>A student's care team now, the longest on it first.</summary>
/// <param name="CanAddAnyone">The caller adds any teacher or specialist of the student's branch.</param>
/// <param name="CanAddMatching">The caller adds those who hold a required specialization.</param>
public sealed record CareTeamPage(
    DiagnosisStudent Student,
    bool CanAddAnyone,
    bool CanAddMatching,
    bool CanRemove,
    IReadOnlyList<CareTeamMemberItem> Members,
    IReadOnlyList<RequiredSpecialization> RequiredSpecializations);

/// <param name="Matches">One of their specializations is among the required ones.</param>
public sealed record CareTeamCandidate(DiagnosisActor User, IReadOnlyList<CatalogName> Specializations, bool Matches);

public sealed record CareTeamStudent(DiagnosisStudent Student, DateTimeOffset AddedAt);

/// <param name="MissingCount">How many required specializations nobody on the care team covers.</param>
public sealed record UncoveredCareTeam(DiagnosisStudent Student, int MissingCount);

public sealed record GetCareTeamQuery(Guid StudentId) : IQuery<CareTeamPage>;

/// <summary>Who can be added: the matching ones first, then by name, at most <see cref="Max"/>. The search is in the name,
/// the English name and the employee code.</summary>
public sealed record ListCareTeamCandidatesQuery(Guid StudentId, string? Search, string? Sort = null) : IQuery<IReadOnlyList<CareTeamCandidate>>
{
    public const int Max = 50;
}

public sealed record AddCareTeamMemberCommand(Guid StudentId, Guid? UserId) : ICommand<CareTeamPage>;

/// <summary>Ends the member's access with their next request. What they entered stays under their name.</summary>
public sealed record RemoveCareTeamMemberCommand(Guid StudentId, Guid UserId) : ICommand<CareTeamPage>;

/// <summary>The students whose care team the caller is on, the last added first.</summary>
public sealed record ListMyCareTeamStudentsQuery(int Page = 1, int PageSize = 20) : IQuery<PageResponse<CareTeamStudent>>;

/// <summary>For a Branch Manager, the applicants and enrolled students of their branches whose care team misses a required
/// specialization, by name; empty for everyone else.</summary>
public sealed record ListUncoveredCareTeamsQuery : IQuery<IReadOnlyList<UncoveredCareTeam>>;
