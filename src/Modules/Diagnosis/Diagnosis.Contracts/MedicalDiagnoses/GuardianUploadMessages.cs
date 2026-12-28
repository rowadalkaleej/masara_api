using BuildingBlocks.Messaging;

namespace Diagnosis.Contracts.MedicalDiagnoses;

/// <summary>An upload as the guardian who sent it sees it: it names nobody of the school and no medical diagnosis.
/// <see cref="State"/>: <c>Waiting</c> or <c>Accepted</c>.</summary>
public sealed record GuardianUploadItem(
    Guid Id, string FileName, long SizeBytes, DateTimeOffset UploadedAt, string State, DateTimeOffset? AcceptedAt);

/// <summary>The same types and size as a medical file, without Excel.</summary>
public sealed record SendGuardianUploadCommand(Guid StudentId, string? FileName, byte[] Content) : ICommand<GuardianUploadItem>;

/// <summary>What the caller sent for their child, the newest first.</summary>
public sealed record ListMyGuardianUploadsQuery(Guid StudentId) : IQuery<IReadOnlyList<GuardianUploadItem>>;

/// <summary>An upload that waits, as a Supervisor of the student sees it. <see cref="Version"/> is the <c>If-Match</c> token of the
/// acceptance. <see cref="UploadedBy"/> is null for a guardian whose account was erased since.</summary>
public sealed record WaitingUploadItem(
    Guid Id, string FileName, string ContentType, long SizeBytes, DiagnosisActor? UploadedBy, DateTimeOffset UploadedAt, uint Version);

/// <summary>Where a medical file came from when a guardian sent it. <see cref="UploadedBy"/> is null when their account was erased since.</summary>
public sealed record AcceptedGuardianUpload(DiagnosisActor? UploadedBy, DateTimeOffset UploadedAt, DiagnosisActor AcceptedBy, DateTimeOffset AcceptedAt);

/// <summary>Those of the student that still wait, the oldest first.</summary>
public sealed record ListWaitingUploadsQuery(Guid StudentId) : IQuery<IReadOnlyList<WaitingUploadItem>>;

/// <summary>A command, because opening a file writes who opened it.</summary>
public sealed record OpenGuardianUploadCommand(Guid Id) : ICommand<MedicalFileContent>;

/// <summary>Makes the upload a file of that kind on exactly one of the two: a medical diagnosis the student has, or a new
/// one.</summary>
public sealed record AcceptGuardianUploadCommand(
    Guid Id, string? Kind, Guid? MedicalDiagnosisId, MedicalDiagnosisInput? NewMedicalDiagnosis, uint? ExpectedVersion) : ICommand<MedicalDiagnosisItem>;
