namespace Diagnosis.Contracts;

/// <summary>The student a record is about. <see cref="Status"/> is the Students module's status (<c>Applicant</c>,
/// <c>Active</c>…); <see cref="BranchId"/> is the student's branch now.</summary>
public sealed record DiagnosisStudent(Guid Id, string StudentNumber, string FullNameAr, string? FullNameEn, string Status, Guid BranchId);

/// <summary>The user who really acted.</summary>
public sealed record DiagnosisActor(Guid Id, string FullName, string? FullNameEn);