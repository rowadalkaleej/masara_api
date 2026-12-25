using BuildingBlocks.Messaging;

namespace Diagnosis.Contracts.EducationalDiagnoses;

/// <summary>The guardian's paper consent as the Supervisor filed it. Nothing in the platform checks it.</summary>
public sealed record ConsentOnFileItem(
    DateOnly ConsentDate, string FileName, string ContentType, long SizeBytes, DiagnosisActor RecordedBy, DateTimeOffset RecordedAt);

/// <summary><see cref="Purpose"/>: <c>FirstDiagnosis</c>. <see cref="State"/>: <c>InProgress</c>. Later tickets add the
/// other values. <see cref="TellGuardian"/> is null until the Supervisor has chosen. <see cref="Version"/> is the
/// <c>If-Match</c> token; saving the consent changes it too. <see cref="CanEdit"/>: the caller is a Supervisor of the
/// student; the other readers change nothing.</summary>
public sealed record EducationalDiagnosisItem(
    Guid Id,
    DiagnosisStudent Student,
    string Purpose,
    string State,
    Guid ReferralId,
    DiagnosisActor StartedBy,
    DateTimeOffset StartedAt,
    ConsentOnFileItem? Consent,
    bool? TellGuardian,
    DiagnosisActor? TellGuardianBy,
    DateTimeOffset? TellGuardianAt,
    bool CanEdit,
    uint Version);

public sealed record EducationalDiagnosisSummary(Guid Id, string Purpose, string State, DateTimeOffset StartedAt, DiagnosisActor StartedBy);

/// <summary>A file opened for reading; the endpoint disposes the stream.</summary>
public sealed record ConsentFile(Stream Content, string ContentType, string FileName);

public sealed record GetEducationalDiagnosisQuery(Guid Id) : IQuery<EducationalDiagnosisItem>;

/// <summary>Every educational diagnosis of the student, the newest first.</summary>
public sealed record ListEducationalDiagnosesQuery(Guid StudentId) : IQuery<IReadOnlyList<EducationalDiagnosisSummary>>;

/// <summary>Saves the consent on file, replacing an earlier one.</summary>
public sealed record SaveConsentCommand(Guid Id, DateOnly? ConsentDate, string? FileName, byte[] Content, uint? ExpectedVersion) : ICommand<EducationalDiagnosisItem>
{
    public const int MaxBytes = 10 * 1024 * 1024;
}

public sealed record GetConsentFileQuery(Guid Id) : IQuery<ConsentFile>;

public sealed record ChooseTellGuardianCommand(Guid Id, bool? TellGuardian, uint? ExpectedVersion) : ICommand<EducationalDiagnosisItem>;