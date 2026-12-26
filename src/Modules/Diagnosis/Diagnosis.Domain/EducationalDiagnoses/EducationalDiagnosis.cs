using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using SharedKernel;

namespace Diagnosis.Domain.EducationalDiagnoses;

/// <summary>Stored by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum EducationalDiagnosisPurpose
{
    FirstDiagnosis,

    /// <summary>A later one, started from the last approved diagnosis.</summary>
    ReDiagnosis,
}

/// <summary>Stored by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum EducationalDiagnosisState
{
    InProgress,

    /// <summary>Every section is signed. It comes and goes by itself with the sections.</summary>
    Submitted,

    /// <summary>Final. The diagnosis stays as history.</summary>
    Cancelled,

    /// <summary>Final. A Supervisor confirmed the decisions and recorded the result.</summary>
    Approved,
}

/// <summary>How severe the Supervisor finds the condition; not the severity as written on a report.</summary>
internal enum DiagnosisDegree
{
    Mild,
    Moderate,
    Severe,
    Profound,
}

/// <summary>Whether the student is eligible for special education.</summary>
internal enum EligibilityOutcome
{
    Eligible,
    NotEligible,
    UnderObservation,
}

/// <summary>What the Supervisor records when they approve. The category is one of the catalog's.</summary>
internal sealed record DiagnosisFindings(
    PickedEntry Category, DiagnosisDegree? Degree, string? Recommendations, EligibilityOutcome Outcome, DateOnly? ReviewDate)
{
    /// <summary>With the other outcomes there is nothing left to decide later.</summary>
    public static bool TakesReviewDate(EligibilityOutcome outcome) => outcome == EligibilityOutcome.UnderObservation;
}

/// <summary>
/// The school team's assessment of a student (glossary: Educational diagnosis, التشخيص التربوي). It starts from an accepted
/// referral, and after an approved one also when a Supervisor decides so; then it is a re-diagnosis either way. It holds the
/// guardian choice; the consent is a record of its own, which no step checks, and so is each section. The audit log tells who
/// approved it and when, without the result.
/// </summary>
internal sealed class EducationalDiagnosis : IAuditable
{
    public const int CancelReasonMaxLength = 1000;
    public const int RecommendationsMaxLength = 8000;

    /// <summary>The weak-point line of the whole school.</summary>
    public const int SchoolWideWeakPointLine = 7;

    private EducationalDiagnosis()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }

    /// <summary>Null on a re-diagnosis that a Supervisor started without a referral.</summary>
    public Guid? ReferralId { get; private set; }

    /// <summary>The approved diagnosis a re-diagnosis started from; null on a first one.</summary>
    public Guid? PreviousDiagnosisId { get; private set; }
    public EducationalDiagnosisPurpose Purpose { get; private set; }
    public EducationalDiagnosisState State { get; private set; }
    public Guid StartedBy { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>Whether the guardian is told that the diagnosis has started; null until the Supervisor chooses.</summary>
    public bool? TellGuardian { get; private set; }

    public Guid? TellGuardianBy { get; private set; }
    public DateTimeOffset? TellGuardianAt { get; private set; }

    /// <summary>The line of this diagnosis alone; null while it has that of the school.</summary>
    public int? WeakPointLineOverride { get; private set; }

    /// <summary>A rating below it is a weak point.</summary>
    public int WeakPointLine => WeakPointLineOverride ?? SchoolWideWeakPointLine;

    /// <summary>When the last section was signed; null while one is not.</summary>
    public DateTimeOffset? SubmittedAt { get; private set; }
    public Guid? CancelledBy { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    [AuditIgnore]
    public string? CancelReason { get; private set; }

    // The result. All of it is null until the diagnosis is approved; then the category, the outcome and the last three are there.
    [AuditIgnore]
    public Guid? CategoryId { get; private set; }

    [AuditIgnore]
    public string? CategoryCode { get; private set; }

    [AuditIgnore]
    public string? CategoryNameAr { get; private set; }

    [AuditIgnore]
    public string? CategoryNameEn { get; private set; }

    /// <summary>The name of a <see cref="DiagnosisDegree"/>.</summary>
    [AuditIgnore]
    public string? Degree { get; private set; }

    [AuditIgnore]
    public string? Recommendations { get; private set; }

    /// <summary>The name of an <see cref="EligibilityOutcome"/>.</summary>
    [AuditIgnore]
    public string? Outcome { get; private set; }

    /// <summary>Only with Under observation: when the Supervisors are reminded to decide.</summary>
    public DateOnly? ReviewDate { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }

    /// <summary>The student's age the approved weak points were worked out with. Kept, so that a birth date corrected later
    /// changes nothing in an approved diagnosis.</summary>
    public int? ApprovedAgeInMonths { get; private set; }
    public uint Version { get; private set; }

    /// <summary>As the catalog named it at the approval.</summary>
    public PickedEntry? Category => CategoryId is { } id ? new PickedEntry(id, CategoryCode!, CategoryNameAr!, CategoryNameEn!) : null;

    /// <summary>Whether anything in it may still change. A student has one open diagnosis at a time.</summary>
    public bool IsOpen => State is EducationalDiagnosisState.InProgress or EducationalDiagnosisState.Submitted;

    public static EducationalDiagnosis StartFirst(Guid studentId, Guid referralId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        ReferralId = referralId,
        Purpose = EducationalDiagnosisPurpose.FirstDiagnosis,
        State = EducationalDiagnosisState.InProgress,
        StartedBy = by,
        StartedAt = now,
    };

    /// <summary>A re-diagnosis. Of the diagnosis before it, only the sections come along
    /// (<see cref="DiagnosisSection.CopyTo"/>).</summary>
    /// <param name="referralId">Null without a referral.</param>
    public static EducationalDiagnosis StartAgain(EducationalDiagnosis lastApproved, Guid? referralId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = lastApproved.StudentId,
        ReferralId = referralId,
        PreviousDiagnosisId = lastApproved.Id,
        Purpose = EducationalDiagnosisPurpose.ReDiagnosis,
        State = EducationalDiagnosisState.InProgress,
        StartedBy = by,
        StartedAt = now,
    };

    /// <summary>A "no" can become a "yes" later. A "yes" is final, because the message has gone out.</summary>
    public Result ChooseTellGuardian(bool tell, Guid by, DateTimeOffset now)
    {
        if (TellGuardian == true)
        {
            return DiagnosisErrors.GuardianAlreadyTold;
        }

        TellGuardian = tell;
        TellGuardianBy = by;
        TellGuardianAt = now;
        return Result.Success();
    }

    /// <summary>Null goes back to the line of the school. The state and the signed sections stay as they are.</summary>
    /// <param name="line">As it was sent, so that half a point is refused and not rounded.</param>
    public Result OverrideWeakPointLine(decimal? line)
    {
        if (!IsOpen)
        {
            return DiagnosisErrors.DiagnosisNotOpen;
        }

        if (line is { } sent && (sent is < SectionSkillItem.LowestRating or > SectionSkillItem.HighestRating || decimal.Truncate(sent) != sent))
        {
            return DiagnosisErrors.LineOutOfRange;
        }

        WeakPointLineOverride = (int?)line;
        return Result.Success();
    }

    /// <summary>Follows the sections of an open diagnosis: Submitted once each one is signed, In progress otherwise.</summary>
    /// <returns>Whether it became Submitted now.</returns>
    public Result<bool> FollowSections(bool allSigned, DateTimeOffset now)
    {
        if (!IsOpen)
        {
            return DiagnosisErrors.DiagnosisNotOpen;
        }

        bool submits = allSigned && State == EducationalDiagnosisState.InProgress;
        if (submits)
        {
            State = EducationalDiagnosisState.Submitted;
            SubmittedAt = now;
        }
        else if (!allSigned)
        {
            State = EducationalDiagnosisState.InProgress;
            SubmittedAt = null;
        }

        return submits;
    }

    public Result Cancel(string? reason, Guid by, DateTimeOffset now)
    {
        if (!IsOpen)
        {
            return DiagnosisErrors.DiagnosisNotOpen;
        }

        State = EducationalDiagnosisState.Cancelled;
        CancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        CancelledBy = by;
        CancelledAt = now;
        return Result.Success();
    }

    /// <summary>Of a Submitted diagnosis, once its decisions are confirmed.</summary>
    /// <param name="ageInMonths">The student's age its weak points were worked out with.</param>
    public Result Approve(DiagnosisFindings findings, int ageInMonths, Guid by, DateTimeOffset now)
    {
        if (State != EducationalDiagnosisState.Submitted)
        {
            return DiagnosisErrors.DiagnosisNotSubmitted;
        }

        if (findings.ReviewDate is not null && !DiagnosisFindings.TakesReviewDate(findings.Outcome))
        {
            return DiagnosisErrors.ReviewDateNotAllowed;
        }

        State = EducationalDiagnosisState.Approved;
        CategoryId = findings.Category.Id;
        CategoryCode = findings.Category.Code;
        CategoryNameAr = findings.Category.NameAr;
        CategoryNameEn = findings.Category.NameEn;
        Degree = findings.Degree?.ToString();
        Recommendations = OptionalText.Clean(findings.Recommendations);
        Outcome = findings.Outcome.ToString();
        ReviewDate = findings.ReviewDate;
        ApprovedBy = by;
        ApprovedAt = now;
        ApprovedAgeInMonths = ageInMonths;
        return Result.Success();
    }
}

/// <summary>
/// The guardian's paper consent, filed with its date and a scan so it can be found later. Optional, and nothing checks
/// it. Saving again adds a row and the one before it stays as history, so the log of openings always says which file was
/// opened. The audit log says who and when, without the file name and the storage key.
/// </summary>
internal sealed class ConsentOnFile : IAuditable
{
    public const int FileNameMaxLength = 200;

    private ConsentOnFile()
    {
    }

    public Guid Id { get; private set; }
    public Guid EducationalDiagnosisId { get; private set; }
    public DateOnly ConsentDate { get; private set; }

    [AuditIgnore]
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }

    [AuditIgnore]
    public string StorageKey { get; private set; } = string.Empty;
    public Guid RecordedBy { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>Null for the consent the diagnosis has now.</summary>
    public DateTimeOffset? ReplacedAt { get; private set; }

    public static ConsentOnFile Record(
        Guid educationalDiagnosisId, DateOnly date, string fileName, string contentType, long sizeBytes, string storageKey, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        EducationalDiagnosisId = educationalDiagnosisId,
        ConsentDate = date,
        FileName = fileName,
        ContentType = contentType,
        SizeBytes = sizeBytes,
        StorageKey = storageKey,
        RecordedBy = by,
        RecordedAt = now,
    };

    public void Replace(DateTimeOffset now) => ReplacedAt = now;
}

/// <summary>Somebody opened the file of a consent. A log, like <see cref="MedicalDiagnoses.MedicalFileOpening"/>.</summary>
internal sealed class ConsentOpening
{
    private ConsentOpening()
    {
    }

    public Guid Id { get; private set; }
    public Guid ConsentId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }

    public static ConsentOpening Of(Guid consentId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ConsentId = consentId,
        OpenedBy = by,
        OpenedAt = now,
    };
}
