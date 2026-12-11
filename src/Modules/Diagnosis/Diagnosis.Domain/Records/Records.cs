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
    public Guid DisciplineId { get; private set; }
    public Guid? SubjectId { get; private set; }
    public string? Role { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static CareTeamMember Create(Guid studentId, Guid yearId, Guid userId, Discipline discipline, Guid? subjectId, string? role, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(), StudentId = studentId, AcademicYearId = yearId, UserId = userId, DisciplineId = discipline.Id,
            SubjectId = discipline.NeedsSubject ? subjectId : null, Role = string.IsNullOrWhiteSpace(role) ? null : role.Trim(), CreatedAt = now,
        };
}

/// <summary>A severity of the record (Q3): a number of the scale's range; per side for hearing and vision.</summary>
internal sealed record SeverityValue(Guid ScaleId, int Value, string? Side);

internal sealed record FieldValue(Guid FieldId, string? Side, decimal? Number, string? Text, DateOnly? Date, bool? Bool, IReadOnlyList<Guid>? OptionIds);

internal sealed record TestResult(string Instrument, Guid? InstrumentId, DateOnly? Date, string? Assessor, string? Result);

// Child rows of a student diagnosis (revision 2, C2): replaced as a whole when the details are saved.

/// <summary><c>student_diagnosis_subtypes</c>.</summary>
internal sealed class StudentSubtype
{
    private StudentSubtype()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentDiagnosisId { get; private set; }
    public Guid SubtypeId { get; private set; }

    public static StudentSubtype Create(Guid subtypeId) => new() { Id = Guid.CreateVersion7(), SubtypeId = subtypeId };
}

/// <summary><c>student_diagnosis_severities</c>.</summary>
internal sealed class StudentSeverity
{
    private StudentSeverity()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentDiagnosisId { get; private set; }
    public Guid ScaleId { get; private set; }
    public int Value { get; private set; }
    public string? Side { get; private set; }
    public int Sequence { get; private set; }

    public static StudentSeverity Create(SeverityValue v, int sequence) =>
        new() { Id = Guid.CreateVersion7(), ScaleId = v.ScaleId, Value = v.Value, Side = v.Side, Sequence = sequence };

    public SeverityValue ToValue() => new(ScaleId, Value, Side);
}

/// <summary><c>student_diagnosis_field_values</c>, with the chosen options in
/// <c>student_diagnosis_field_value_options</c>.</summary>
internal sealed class StudentFieldValue
{
    private readonly List<StudentFieldOption> _options = [];

    private StudentFieldValue()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentDiagnosisId { get; private set; }
    public Guid FieldId { get; private set; }
    public string? Side { get; private set; }
    public decimal? Number { get; private set; }
    public string? Text { get; private set; }
    public DateOnly? Date { get; private set; }
    public bool? Bool { get; private set; }
    public int Sequence { get; private set; }
    public IReadOnlyList<StudentFieldOption> Options => _options;

    public static StudentFieldValue Create(FieldValue v, int sequence)
    {
        StudentFieldValue row = new()
        {
            Id = Guid.CreateVersion7(), FieldId = v.FieldId, Side = v.Side, Number = v.Number, Text = v.Text, Date = v.Date, Bool = v.Bool, Sequence = sequence,
        };
        row._options.AddRange((v.OptionIds ?? []).Select(StudentFieldOption.Create));
        return row;
    }

    public FieldValue ToValue() =>
        new(FieldId, Side, Number, Text, Date, Bool, _options.Count == 0 ? null : [.. _options.OrderBy(o => o.Id).Select(o => o.OptionId)]);
}

internal sealed class StudentFieldOption
{
    private StudentFieldOption()
    {
    }

    public Guid Id { get; private set; }
    public Guid FieldValueId { get; private set; }
    public Guid OptionId { get; private set; }

    public static StudentFieldOption Create(Guid optionId) => new() { Id = Guid.CreateVersion7(), OptionId = optionId };
}

/// <summary><c>student_diagnosis_tests</c>.</summary>
internal sealed class StudentTest
{
    private StudentTest()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentDiagnosisId { get; private set; }
    public string Instrument { get; private set; } = null!;
    public Guid? InstrumentId { get; private set; }
    public DateOnly? Date { get; private set; }
    public string? Assessor { get; private set; }
    public string? Result { get; private set; }
    public int Sequence { get; private set; }

    public static StudentTest Create(TestResult t, int sequence) =>
        new()
        {
            Id = Guid.CreateVersion7(), Instrument = t.Instrument, InstrumentId = t.InstrumentId, Date = t.Date, Assessor = t.Assessor, Result = t.Result,
            Sequence = sequence,
        };

    public TestResult ToValue() => new(Instrument, InstrumentId, Date, Assessor, Result);
}

/// <summary><c>student_diagnosis_parts</c>: a student diagnosis that a composite one is made of.</summary>
internal sealed class StudentDiagnosisPart
{
    private StudentDiagnosisPart()
    {
    }

    public Guid Id { get; private set; }
    public Guid CompositeId { get; private set; }
    public Guid PartId { get; private set; }

    public static StudentDiagnosisPart Create(Guid partId) => new() { Id = Guid.CreateVersion7(), PartId = partId };
}

/// <summary>The common report fields of a student diagnosis (diagnoses.md §1).</summary>
internal sealed record DiagnosisReport(
    string? ClassificationSystem, string? ClassificationCode, DateOnly? DiagnosedOn, string? SourceType, string? SourceName, string? SourceCity,
    string? ProfessionalName, string? ProfessionalSpecialization, string? ProfessionalLicence, string? ReportNumber, DateOnly? ReportDate,
    string? ReportLanguage, string? Recommendations, DateOnly? ReevaluateOn, DateOnly? ReportValidUntil, string? Notes);

/// <summary>
/// A diagnosis of a student (DX5–DX8): status machine Suspected → UnderAssessment → Confirmed | RuledOut, and
/// Confirmed → NoLongerApplies; history rows for every move; at most one primary (confirmed) per student. The record
/// follows the student across branches; <see cref="BranchId"/> is the branch at recording (DX19) and
/// <see cref="CurrentBranchId"/> the student's branch now, which branch reports, reminders and home lists use.
/// </summary>
internal sealed class StudentDiagnosis : IAuditable
{
    private readonly List<DiagnosisStatusChange> _history = [];
    private readonly List<DiagnosisAttachment> _attachments = [];
    private readonly List<StudentSubtype> _subtypes = [];
    private readonly List<StudentSeverity> _severities = [];
    private readonly List<StudentFieldValue> _values = [];
    private readonly List<StudentTest> _tests = [];
    private readonly List<StudentDiagnosisPart> _parts = [];

    private StudentDiagnosis()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid BranchId { get; private set; }

    /// <summary>The student's current branch, moved with the student (review 2026-12-11, finding 1).</summary>
    public Guid CurrentBranchId { get; private set; }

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
    public IReadOnlyList<StudentSubtype> SubtypeRows => _subtypes;
    public IReadOnlyList<StudentSeverity> SeverityRows => _severities;
    public IReadOnlyList<StudentFieldValue> ValueRows => _values;
    public IReadOnlyList<StudentTest> TestRows => _tests;
    public IReadOnlyList<StudentDiagnosisPart> PartRows => _parts;

    public IReadOnlyList<Guid> SubtypeIds => [.. _subtypes.Select(s => s.SubtypeId)];
    public IReadOnlyList<SeverityValue> Severities => [.. _severities.OrderBy(s => s.Sequence).Select(s => s.ToValue())];
    public IReadOnlyList<FieldValue> Values => [.. _values.OrderBy(v => v.Sequence).Select(v => v.ToValue())];
    public IReadOnlyList<TestResult> Tests => [.. _tests.OrderBy(t => t.Sequence).Select(t => t.ToValue())];

    /// <summary>For a composite diagnosis (multiple disabilities): the student's diagnoses it is made of.</summary>
    public IReadOnlyList<Guid> PartOfIds => [.. _parts.Select(p => p.PartId)];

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
            Id = Guid.CreateVersion7(), StudentId = studentId, BranchId = branchId, CurrentBranchId = branchId, DiagnosisId = diagnosisId, Status = status, CreatedAt = now, CreatedBy = by,
            ReplacesId = replacesId,
        };
        record._history.Add(DiagnosisStatusChange.Create(record.Id, null, status, null, by, now));
        return record;
    }

    /// <summary>The student moved to another branch: the record follows it.</summary>
    public void FollowStudent(Guid branchId) => CurrentBranchId = branchId;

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
        if (!SubtypeIds.Order().SequenceEqual(subtypeIds.Distinct().Order()))
        {
            _subtypes.Clear();
            _subtypes.AddRange(subtypeIds.Distinct().Select(StudentSubtype.Create));
        }

        if (!Severities.SequenceEqual(severities))
        {
            _severities.Clear();
            _severities.AddRange(severities.Select((v, i) => StudentSeverity.Create(v, i + 1)));
        }

        if (!Values.Select(Key).SequenceEqual(values.Select(Key)))
        {
            _values.Clear();
            _values.AddRange(values.Select((v, i) => StudentFieldValue.Create(v, i + 1)));
        }

        if (!Tests.SequenceEqual(tests))
        {
            _tests.Clear();
            _tests.AddRange(tests.Select((t, i) => StudentTest.Create(t, i + 1)));
        }

        if (!PartOfIds.Order().SequenceEqual(partOfIds.Distinct().Order()))
        {
            _parts.Clear();
            _parts.AddRange(partOfIds.Distinct().Select(StudentDiagnosisPart.Create));
        }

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

    private static string Key(FieldValue v) =>
        $"{v.FieldId}|{v.Side}|{v.Number}|{v.Text}|{v.Date}|{v.Bool}|{string.Join(',', (v.OptionIds ?? []).Order())}";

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
