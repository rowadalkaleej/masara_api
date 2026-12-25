using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Diagnosis.Contracts.Referrals;

/// <summary>A referral. <see cref="State"/>: <c>Submitted</c>, <c>Accepted</c> or <c>Declined</c>.
/// <see cref="EducationalDiagnosisId"/> is given to those who can open it: everyone who reads the student's diagnosis.
/// <see cref="CanDecide"/>: the caller may accept or decline it now.</summary>
public sealed record ReferralItem(
    Guid Id,
    DiagnosisStudent Student,
    string Report,
    string State,
    DiagnosisActor SentBy,
    DateTimeOffset SentAt,
    DiagnosisActor? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? DeclineReason,
    Guid? EducationalDiagnosisId,
    bool CanDecide);

public sealed record SendReferralCommand(Guid StudentId, string? Report) : ICommand<ReferralItem>;

/// <summary>Accepting starts the student's educational diagnosis.</summary>
public sealed record AcceptReferralCommand(Guid Id) : ICommand<ReferralItem>;

public sealed record DeclineReferralCommand(Guid Id, string? Reason) : ICommand<ReferralItem>;

public sealed record GetReferralQuery(Guid Id) : IQuery<ReferralItem>;

/// <summary>The referrals of the students the caller supervises, newest first; empty for everyone else. With
/// <see cref="StudentId"/>, those of that student for everyone who reads the student's diagnosis.</summary>
public sealed record ListReferralsQuery(string? State, Guid? BranchId, Guid? StudentId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<ReferralItem>>;

/// <summary>The referrals the caller sent, newest first.</summary>
public sealed record ListMyReferralsQuery(string? State, Guid? StudentId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<ReferralItem>>;