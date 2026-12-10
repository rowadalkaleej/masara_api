using SharedKernel;

namespace Diagnosis.Domain.Records;

/// <summary>A member of a student's care team for an academic year (R10): who fills which discipline's section.</summary>
internal sealed class CareTeamMember : IAuditable
{
    public const int RoleMaxLength = 100;

    private CareTeamMember()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid AcademicYearId { get; private set; }
    public Guid UserId { get; private set; }
    public Discipline Discipline { get; private set; }
    public Guid? SubjectId { get; private set; }
    public string? Role { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static CareTeamMember Create(Guid studentId, Guid yearId, Guid userId, Discipline discipline, Guid? subjectId, string? role, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(), StudentId = studentId, AcademicYearId = yearId, UserId = userId, Discipline = discipline,
            SubjectId = discipline == Discipline.SubjectTeacher ? subjectId : null, Role = string.IsNullOrWhiteSpace(role) ? null : role.Trim(), CreatedAt = now,
        };
}

internal sealed record SeverityValue(Guid ScaleId, Guid LevelId, string? Side);

internal sealed record FieldValue(Guid FieldId, string? Side, decimal? Number, string? Text, DateOnly? Date, bool? Bool, IReadOnlyList<Guid>? OptionIds);

internal sealed record TestResult(string Instrument, Guid? InstrumentId, DateOnly? Date, string? Assessor, string? Result);

/// <summary>The common report fields of a student diagnosis (diagnoses.md §1).</summary>
internal sealed record DiagnosisReport(
    string? ClassificationSystem, string? ClassificationCode, DateOnly? DiagnosedOn, string? SourceType, string? SourceName, string? SourceCity,
    string? ProfessionalName, string? ProfessionalSpecialization, string? ProfessionalLicence, string? ReportNumber, DateOnly? ReportDate,
    string? ReportLanguage, string? Recommendations, DateOnly? ReevaluateOn, DateOnly? ReportValidUntil, string? Notes);

/// <summary>
/// A diagnosis of a student (DX5–DX8): status machine Suspected → UnderAssessment → Confirmed | RuledOut, and
/// Confirmed → NoLongerApplies; history rows for every move; at most one primary (confirmed) per student. The record
/// follows the student across branches; <see cref="BranchId"/> is the branch at recording (DX19).
/// </summary>
internal sealed class StudentDiagnosis : IAuditable
{
    private readonly List<DiagnosisStatusChange> _history = [];
    private readonly List<DiagnosisAttachment> _attachments = [];

    private StudentDiagnosis()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid DiagnosisId { get; private set; }
    public DiagnosisStatus Status { get; private set; }
    public bool IsPrimary { get; private set; }
    public string? ClassificationSystem { get; private set; }
    public string? ClassificationCode { get; private set; }
    public DateOnly? DiagnosedOn { get; private set; }
    public string? SourceType { get; private set; }
    public string? SourceName { get; private set; }
    public string? SourceCity { get; private set; }
    public string? ProfessionalName { get; private set; }
    public string? ProfessionalSpecialization { get; private set; }
    public string? ProfessionalLicence { get; private set; }
    public string? ReportNumber { get; private set; }
    public DateOnly? ReportDate { get; private set; }
    public string? ReportLanguage { get; private set; }
    public string? Recommendations { get; private set; }
    public DateOnly? ReevaluateOn { get; private set; }
    public DateOnly? ReportValidUntil { get; private set; }
    public string? Notes { get; private set; }
    public IReadOnlyList<Guid> SubtypeIds { get; private set; } = [];
    public IReadOnlyList<SeverityValue> Severities { get; private set; } = [];
    public IReadOnlyList<FieldValue> Values { get; private set; } = [];
    public IReadOnlyList<TestResult> Tests { get; private set; } = [];

    /// <summary>For a composite diagnosis (multiple disabilities): the student's diagnoses it is made of.</summary>
    public IReadOnlyList<Guid> PartOfIds { get; private set; } = [];

    /// <summary>A secondary diagnosis caused by another of the student's diagnoses.</summary>
    public Guid? CausedById { get; private set; }

    public Guid? ReplacesId { get; private set; }
    public DateTimeOffset? VerifiedAt { get; private set; }
    public Guid? VerifiedBy { get; private set; }
    public DateOnly? LastReminderOn { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public uint Version { get; private set; }

    public IReadOnlyList<DiagnosisStatusChange> History => _history;
    public IReadOnlyList<DiagnosisAttachment> Attachments => _attachments;

    public bool IsClosed => Status is DiagnosisStatus.RuledOut or DiagnosisStatus.NoLongerApplies;

    public static StudentDiagnosis Record(Guid studentId, Guid branchId, Guid diagnosisId, DiagnosisStatus status, Guid? by, DateTimeOffset now, Guid? replacesId = null)
    {
        if (status is not (DiagnosisStatus.Suspected or DiagnosisStatus.UnderAssessment))
        {
            throw new InvalidOperationException("A diagnosis starts suspected or under assessment.");
        }

        StudentDiagnosis record = new()
        {
            Id = Guid.CreateVersion7(), StudentId = studentId, BranchId = branchId, DiagnosisId = diagnosisId, Status = status, CreatedAt = now, CreatedBy = by,
            ReplacesId = replacesId,
        };
        record._history.Add(DiagnosisStatusChange.Create(record.Id, null, status, null, by, now));
        return record;
    }

    public void SetDetails(DiagnosisReport report, IReadOnlyList<Guid> subtypeIds, IReadOnlyList<SeverityValue> severities, IReadOnlyList<FieldValue> values,
        IReadOnlyList<TestResult> tests, IReadOnlyList<Guid> partOfIds, Guid? causedById)
    {
        ClassificationSystem = Clean(report.ClassificationSystem);
        ClassificationCode = Clean(report.ClassificationCode);
        DiagnosedOn = report.DiagnosedOn;
        SourceType = Clean(report.SourceType);
        SourceName = Clean(report.SourceName);
        SourceCity = Clean(report.SourceCity);
        ProfessionalName = Clean(report.ProfessionalName);
        ProfessionalSpecialization = Clean(report.ProfessionalSpecialization);
        ProfessionalLicence = Clean(report.ProfessionalLicence);
        ReportNumber = Clean(report.ReportNumber);
        ReportDate = report.ReportDate;
        ReportLanguage = Clean(report.ReportLanguage);
        Recommendations = Clean(report.Recommendations);
        if (ReevaluateOn != report.ReevaluateOn || ReportValidUntil != report.ReportValidUntil)
        {
            LastReminderOn = null;
        }

        ReevaluateOn = report.ReevaluateOn;
        ReportValidUntil = report.ReportValidUntil;
        Notes = Clean(report.Notes);
        SubtypeIds = subtypeIds;
        Severities = severities;
        Values = values;
        Tests = tests;
        PartOfIds = partOfIds;
        CausedById = causedById;
    }

    /// <summary>Whether <paramref name="to"/> is an allowed move from the current status (DX5).</summary>
    public bool CanMoveTo(DiagnosisStatus to) => (Status, to) switch
    {
        (DiagnosisStatus.Suspected, DiagnosisStatus.UnderAssessment or DiagnosisStatus.Confirmed or DiagnosisStatus.RuledOut) => true,
        (DiagnosisStatus.UnderAssessment, DiagnosisStatus.Confirmed or DiagnosisStatus.RuledOut) => true,
        (DiagnosisStatus.Confirmed, DiagnosisStatus.NoLongerApplies) => true,
        _ => false,
    };

    /// <summary>Moves the status; confirming stamps the verifier; leaving Confirmed clears the primary flag.</summary>
    public void MoveTo(DiagnosisStatus to, string? reason, Guid? by, DateTimeOffset now)
    {
        if (!CanMoveTo(to))
        {
            throw new InvalidOperationException($"Cannot move from {Status} to {to}.");
        }

        _history.Add(DiagnosisStatusChange.Create(Id, Status, to, Clean(reason), by, now));
        Status = to;
        if (to == DiagnosisStatus.Confirmed)
        {
            VerifiedAt = now;
            VerifiedBy = by;
        }
        else
        {
            IsPrimary = false;
        }
    }

    public void SetPrimary(bool primary) => IsPrimary = primary && Status == DiagnosisStatus.Confirmed;

    public DiagnosisAttachment Attach(string kind, string fileName, string contentType, long size, string storageKey, Guid? by, DateTimeOffset now)
    {
        var attachment = DiagnosisAttachment.Create(Id, StudentId, kind, fileName, contentType, size, storageKey, by, now);
        _attachments.Add(attachment);
        return attachment;
    }

    public void Detach(DiagnosisAttachment attachment) => _attachments.Remove(attachment);

    public void Reminded(DateOnly on) => LastReminderOn = on;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed class DiagnosisStatusChange
{
    public const int ReasonMaxLength = 1000;

    private DiagnosisStatusChange()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentDiagnosisId { get; private set; }
    public DiagnosisStatus? From { get; private set; }
    public DiagnosisStatus To { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }
    public Guid? ChangedBy { get; private set; }

    public static DiagnosisStatusChange Create(Guid recordId, DiagnosisStatus? from, DiagnosisStatus to, string? reason, Guid? by, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), StudentDiagnosisId = recordId, From = from, To = to, Reason = reason, ChangedAt = now, ChangedBy = by };
}

/// <summary>A file of a student diagnosis (report, score sheet, audiogram…). Read only through the checked endpoint;
/// the storage key never leaves the server.</summary>
internal sealed class DiagnosisAttachment : IAuditable
{
    public static readonly IReadOnlyList<string> Kinds = ["Report", "ScoreSheet", "Audiogram", "EyeReport", "GeneticTest", "Translation", "Other"];

    private DiagnosisAttachment()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentDiagnosisId { get; private set; }
    public Guid StudentId { get; private set; }
    public string Kind { get; private set; } = null!;
    public string FileName { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public string StorageKey { get; private set; } = null!;
    public DateTimeOffset UploadedAt { get; private set; }
    public Guid? UploadedBy { get; private set; }

    public static DiagnosisAttachment Create(Guid recordId, Guid studentId, string kind, string fileName, string contentType, long size, string key, Guid? by,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(), StudentDiagnosisId = recordId, StudentId = studentId, Kind = kind, FileName = fileName, ContentType = contentType,
            SizeBytes = size, StorageKey = key, UploadedAt = now, UploadedBy = by,
        };
}

/// <summary>A student's disability profile (DX11, DX12): Noor category, disability card, family history and chronic
/// conditions (no medication names).</summary>
internal sealed class DisabilityProfile : IAuditable
{
    private DisabilityProfile()
    {
    }

    public Guid StudentId { get; private set; }
    public Guid? NoorCategoryId { get; private set; }
    public string? DisabilityCardNumber { get; private set; }
    public DateOnly? DisabilityCardExpiry { get; private set; }
    public bool? FamilyHistory { get; private set; }
    public string? FamilyHistoryRelation { get; private set; }
    public string? ChronicConditions { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint Version { get; private set; }

    public static DisabilityProfile Create(Guid studentId) => new() { StudentId = studentId };

    public void Set(Guid? noorCategoryId, string? cardNumber, DateOnly? cardExpiry, bool? familyHistory, string? relation, string? chronic, DateTimeOffset now)
    {
        NoorCategoryId = noorCategoryId;
        DisabilityCardNumber = string.IsNullOrWhiteSpace(cardNumber) ? null : cardNumber.Trim();
        DisabilityCardExpiry = cardExpiry;
        FamilyHistory = familyHistory;
        FamilyHistoryRelation = familyHistory == true && !string.IsNullOrWhiteSpace(relation) ? relation.Trim() : null;
        ChronicConditions = string.IsNullOrWhiteSpace(chronic) ? null : chronic.Trim();
        UpdatedAt = now;
    }
}
