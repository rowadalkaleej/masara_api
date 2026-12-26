using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Diagnosis.Contracts.Referrals;

/// <summary>A referral. <see cref="State"/>: <c>Submitted</c>, <c>Accepted</c> or <c>Declined</c>.
/// <see cref="EducationalDiagnosisId"/> is given to those who can open it: everyone who reads the student's diagnosis.
/// <see cref="CanDecide"/>: the caller may accept or decline it now. <see cref="StartsReDiagnosis"/>: it is Submitted and the
/// student has an approved diagnosis, so accepting it starts a re-diagnosis; false for a sender who does not read the student's
/// diagnosis.</summary>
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
    bool CanDecide,
    bool StartsReDiagnosis);

public sealed record SendReferralCommand(Guid StudentId, string? Report) : ICommand<ReferralItem>;

/// <summary>Accepting starts the student's educational diagnosis: a re-diagnosis when they have an approved one, otherwise a
/// first diagnosis.</summary>
/// <param name="UseNewVersionOf">As on <see cref="EducationalDiagnoses.StartReDiagnosisCommand"/>; null for none.</param>
public sealed record AcceptReferralCommand(Guid Id, IReadOnlyList<Guid>? UseNewVersionOf) : ICommand<ReferralItem>;

public sealed record DeclineReferralCommand(Guid Id, string? Reason) : ICommand<ReferralItem>;

public sealed record GetReferralQuery(Guid Id) : IQuery<ReferralItem>;

/// <summary>The referrals of the students the caller supervises, newest first; empty for everyone else. With
/// <see cref="StudentId"/>, those of that student for everyone who reads the student's diagnosis.</summary>
public sealed record ListReferralsQuery(string? State, Guid? BranchId, Guid? StudentId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<ReferralItem>>;

/// <summary>The referrals the caller sent, newest first.</summary>
public sealed record ListMyReferralsQuery(string? State, Guid? StudentId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<ReferralItem>>;