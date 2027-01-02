using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;

namespace Students.Contracts.Erasure;

/// <param name="AskedBy"><c>Guardian</c> with <paramref name="GuardianUserId"/>, <c>Student</c>, or <c>FormerGuardian</c> with <paramref name="Name"/> and
/// <paramref name="Relation"/>.</param>
/// <param name="Contact">A phone number or an e-mail address. Needed only to tell the person of the answer.</param>
/// <param name="GuardianshipProof">What was shown to prove that the guardianship continues, once the student is 18.</param>
public sealed record ErasureRequestInput(
    string? AskedBy, Guid? GuardianUserId = null, string? Name = null, string? Relation = null, string? Contact = null, string? GuardianshipProof = null);

[RequiresPermission(StudentsPermissions.ErasureRequest)]
public sealed record RecordErasureRequestCommand(Guid StudentId, ErasureRequestInput Input) : ICommand<ErasureRequestItem>;

/// <param name="Open">Only those that wait for a decision, or only those that do not.</param>
public sealed record ListErasureRequestsQuery(bool? Open, Guid? StudentId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<ErasureRequestItem>>;

public sealed record GetErasureRequestQuery(Guid Id) : IQuery<ErasureRequestItem>;

/// <summary>What an approval would do now.</summary>
[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record GetErasurePreviewQuery(Guid RequestId) : IQuery<ErasurePreview>;

/// <param name="Parts">What <see cref="ErasurePreview.Goes"/> said. Refused when it is something else by now.</param>
/// <param name="Tell">Whether the person who asked is told. Never assumed.</param>
[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record ApproveErasureRequestCommand(Guid RequestId, IReadOnlyList<string>? Parts, bool? Tell, string? Note) : ICommand<ErasureApproved>;

/// <param name="Reason"><c>StillEnrolled</c>, <c>LawSetsPeriod</c>, <c>CourtCase</c>, <c>RepeatedWithoutCause</c> or <c>UnusualEffort</c>.</param>
/// <param name="Tell">Whether the person who asked is told. Never assumed.</param>
[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record RefuseErasureRequestCommand(Guid RequestId, string? Reason, bool? Tell, string? Note) : ICommand<ErasureRequestItem>;

/// <param name="Reason">In the words that the person is told.</param>
/// <param name="Tell">Whether the person who asked is told. Never assumed.</param>
[RequiresPermission(StudentsPermissions.ErasureDecide)]
public sealed record ExtendErasureRequestCommand(Guid RequestId, int Days, string? Reason, bool? Tell) : ICommand<ErasureRequestItem>;

/// <summary>What is about the student is null once their row is gone. What names the person who asked is null after an erasure.</summary>
/// <param name="Name">Who asked, as it was recorded then. It has no English one beside it.</param>
/// <param name="DaysLeft">Below zero when the time has passed; null once it is decided.</param>
/// <param name="IsRecordedByHidden">Somebody recorded it whom the caller may not know, by the rule of <c>IVisibleUsers</c>. The answer says it only when it is
/// true.</param>
public sealed record ErasureRequestItem(
    Guid Id, Guid StudentId, string? StudentNameAr, string? StudentNameEn, string? StudentNumber, Guid? BranchId, string? StudentStatus,
    string AskedBy, string? Name, string? Relation, string? Contact, string? GuardianshipProof,
    DateTimeOffset RecordedAt, string? RecordedByName, string? RecordedByNameEn, DateOnly DueOn, int? DaysLeft, ErasureExtensionItem? Extension, ErasureDecisionItem? Decision,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsRecordedByHidden = false);

/// <param name="Telling"><c>No</c> when it was not chosen, else <c>Waiting</c>, <c>Sent</c> or <c>Failed</c>.</param>
/// <param name="IsByHidden">As <c>IsRecordedByHidden</c> in <see cref="ErasureRequestItem"/>.</param>
public sealed record ErasureExtensionItem(
    int Days, string? Reason, DateTimeOffset At, string? ByName, string? ByNameEn, string Telling,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsByHidden = false);

/// <param name="Note">Null too for who may not decide.</param>
/// <param name="Telling">As in <see cref="ErasureExtensionItem"/>.</param>
/// <param name="IsByHidden">As in <see cref="ErasureExtensionItem"/>.</param>
public sealed record ErasureDecisionItem(
    string Decision, string? RefusalReason, string? Note, DateTimeOffset At, string? ByName, string? ByNameEn, string Telling,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsByHidden = false);

/// <param name="Goes">Names of <see cref="ErasureParts"/>.</param>
/// <param name="Stays">Names of <see cref="ErasureParts"/>.</param>
/// <param name="MedicalKeptUntil">The last day. Null when the medical records go, and when nobody knows the day the student left.</param>
/// <param name="MedicalKeptBecause"><c>LawSetsPeriod</c>, or null when they go.</param>
/// <param name="BackupExpiresOn">The day on which the last backup with the data expires, if it is erased today.</param>
public sealed record ErasurePreview(
    Guid RequestId, Guid StudentId, string StudentNameAr, string? StudentNameEn, IReadOnlyList<string> Goes, IReadOnlyList<string> Stays,
    DateOnly? MedicalKeptUntil, string? MedicalKeptBecause, DateOnly BackupExpiresOn, bool IsActive, bool IsOnHold);

/// <param name="Recipients">Who received data of the student and is asked to destroy it. Kept nowhere: it is said once.</param>
public sealed record ErasedStudent(
    Guid StudentId, IReadOnlyList<string> Parts, DateTimeOffset ErasedAt, DateOnly? MedicalKeptUntil, DateOnly BackupExpiresOn, IReadOnlyList<RecipientItem> Recipients);

/// <param name="Kind"><c>Guardian</c>, <c>OutsideCentre</c> or <c>PrintedIep</c>.</param>
/// <param name="NameEn">The English name of somebody with an account who has one.</param>
public sealed record RecipientItem(string Kind, string Name, string? NameEn);

public sealed record ErasureApproved(ErasureRequestItem Request, ErasedStudent Erased);
