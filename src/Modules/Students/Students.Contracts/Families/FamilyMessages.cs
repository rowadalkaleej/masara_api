using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;

namespace Students.Contracts.Families;

// Students plan ST2: guardians (parents are users, S2), families (S3), brothers and sisters (S4) and the relations
// view. Messages by student id are checked against the student's branch in the handler (404 outside it).

/// <summary>
/// How a guardian is linked to the student. <see cref="Relation"/> is <c>Father</c>, <c>Mother</c>,
/// <c>Grandfather</c>, <c>Grandmother</c>, <c>Uncle</c>, <c>Aunt</c>, <c>Brother</c>, <c>Sister</c> or <c>Other</c>
/// (with <see cref="RelationOther"/> and <see cref="KinshipDegree"/>). A guardian who is not the father or mother
/// always has access (F4); a deceased guardian never has.
/// </summary>
public sealed record GuardianLinkInput(
    string? Relation,
    string? RelationOther = null,
    int? KinshipDegree = null,
    bool HasAccess = true,
    bool IsPrimary = false,
    bool IsLegalGuardian = false,
    bool IsEmergencyContact = false,
    bool? LivesWithStudent = null,
    bool IsAlive = true,
    int? Priority = null);

public sealed record GuardianItem(
    Guid UserId,
    string Relation,
    string? RelationOther,
    int KinshipDegree,
    bool HasAccess,
    bool IsPrimary,
    bool IsLegalGuardian,
    bool IsEmergencyContact,
    bool? LivesWithStudent,
    bool IsAlive,
    int Priority,
    ParentAccount Parent);

public sealed record ListGuardiansQuery(Guid StudentId) : IQuery<IReadOnlyList<GuardianItem>>;

/// <summary>Links a guardian: an existing user (<paramref name="UserId"/>), or the user found by the ID number,
/// phone or email in <paramref name="Parent"/>, or a new user made from it (email and phone required, F2).</summary>
/// <summary>A guardian given with a new student (review fix): an existing user, or a parent account to find or
/// create.</summary>
public sealed record NewGuardianInput(Guid? UserId, ParentAccountInput? Parent, GuardianLinkInput? Link);

public sealed record AddGuardianCommand(Guid StudentId, Guid? UserId, ParentAccountInput? Parent, GuardianLinkInput Link) : ICommand<GuardianItem>;

/// <summary>Changes the link and, when <paramref name="Parent"/> is given, the parent's account fields.</summary>
public sealed record UpdateGuardianCommand(Guid StudentId, Guid UserId, ParentAccountInput? Parent, uint? ParentVersion, GuardianLinkInput Link)
    : ICommand<GuardianItem>;

/// <summary>Unlinks a guardian; the next one by priority becomes primary when the primary is removed.</summary>
public sealed record RemoveGuardianCommand(Guid StudentId, Guid UserId) : ICommand;

public sealed record ParentListItem(
    Guid UserId, string FullName, string? FullNameEn, string? Phone, string Email, bool IsActive, bool HasParentRole, int ChildrenCount);

/// <summary>Guardians of the branch's students: search name, phone, email or ID number.</summary>
[RequiresPermission(StudentsPermissions.ParentsManage)]
public sealed record ListParentsQuery(Guid BranchId, string? Search, int Page = 1, int PageSize = 20, string? Sort = null)
    : IQuery<PageResponse<ParentListItem>>, IBranchScoped;

/// <summary>The user with this ID number, phone or email (exact), to link as a guardian; 404 when none.</summary>
[RequiresPermission(StudentsPermissions.ParentsManage)]
public sealed record FindParentQuery(Guid BranchId, string? NationalId, string? Phone, string? Email) : IQuery<ParentAccount>, IBranchScoped;

/// <summary>A child of a parent. A child in a branch where the caller may not view students shows only its
/// name, branch and grade (<see cref="IsLimited"/>, S10).</summary>
public sealed record ParentChild(
    Guid StudentId, string FullNameAr, string? FullNameEn, Guid BranchId, string? BranchNameAr, string? BranchNameEn, string Relation, bool IsPrimary, bool HasAccess, bool IsLimited,
    string? GradeNameAr = null, string? GradeNameEn = null);

public sealed record ParentDetails(ParentAccount Parent, IReadOnlyList<ParentChild> Children);

/// <summary>A guardian of a student of the branch, with all their children.</summary>
[RequiresPermission(StudentsPermissions.ParentsManage)]
public sealed record GetParentQuery(Guid BranchId, Guid UserId) : IQuery<ParentDetails>, IBranchScoped;

/// <summary>The family part of the social research form (S5).</summary>
public sealed record FamilyInput(
    string? FamilyCardNumber = null,
    Guid? HeadUserId = null,
    AddressFields? Address = null,
    int? MembersCount = null,
    int? SonsCount = null,
    int? DaughtersCount = null,
    string? HousingType = null,
    string? IncomeLevel = null,
    bool? ParentsRelated = null,
    string? ParentsRelationText = null,
    bool? HasFamilyProblems = null);

public sealed record FamilyMember(
    Guid StudentId, string FullNameAr, string? FullNameEn, string Gender, Guid BranchId, string? BranchNameAr, string? BranchNameEn, bool IsLimited,
    string? GradeNameAr = null, string? GradeNameEn = null);

public sealed record FamilyDetails(
    Guid Id,
    string? FamilyCardNumber,
    Guid? HeadUserId,
    AddressFields Address,
    int? MembersCount,
    int? SonsCount,
    int? DaughtersCount,
    string? HousingType,
    string? IncomeLevel,
    bool? ParentsRelated,
    string? ParentsRelationText,
    bool? HasFamilyProblems,
    IReadOnlyList<FamilyMember> Members,
    uint Version);

public sealed record GetFamilyQuery(Guid Id) : IQuery<FamilyDetails>;

public sealed record UpdateFamilyCommand(Guid Id, FamilyInput Input, uint? ExpectedVersion) : ICommand<FamilyDetails>;

/// <summary>The names of families by their ids, for a page that holds bare ids. An id is left out when no family has it that the caller may read.</summary>
public sealed record NameFamiliesQuery(IReadOnlyList<Guid> Ids) : IQuery<IReadOnlyList<FamilyName>>;

/// <summary>A family is called by the family name of its eldest child in the branches where the caller reads families. Two families can share it, so
/// the card number comes along once it is known.</summary>
public sealed record FamilyName(Guid Id, string NameAr, string? NameEn, string? FamilyCardNumber);

/// <summary>A brother or sister at the school. <see cref="Source"/> is <c>SameFamily</c> or <c>Added</c>;
/// <see cref="Relation"/> is <c>Brother</c> or <c>Sister</c>. One the caller may not view in its branch shows only
/// name, branch and grade (<see cref="IsLimited"/>, S10).</summary>
public sealed record SiblingItem(
    Guid StudentId,
    string FullNameAr,
    string? FullNameEn,
    string Relation,
    string Source,
    Guid BranchId,
    string? BranchNameAr,
    string? BranchNameEn,
    string? StudentNumber,
    string? Status,
    bool IsLimited,
    string? GradeNameAr = null,
    string? GradeNameEn = null);

public sealed record StudentRelations(IReadOnlyList<GuardianItem> Guardians, FamilyDetails? Family, IReadOnlyList<SiblingItem> Siblings);

/// <summary>Guardians, family and brothers and sisters of a student (the manager's relations view).</summary>
public sealed record GetStudentRelationsQuery(Guid StudentId) : IQuery<StudentRelations>;

public sealed record AddSiblingCommand(Guid StudentId, Guid OtherStudentId) : ICommand<IReadOnlyList<SiblingItem>>;

public sealed record RemoveSiblingCommand(Guid StudentId, Guid OtherStudentId) : ICommand;

public sealed record ParentLinked(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid UserId, bool HasAccess) : BuildingBlocks.Events.IIntegrationEvent;
