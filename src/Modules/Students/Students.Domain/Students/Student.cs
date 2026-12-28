using SharedKernel;
using SharedKernel.People;

namespace Students.Domain.Students;

/// <summary>Stored as a small integer; the API uses the names.</summary>
internal enum StudentGender : short
{
    Male = 1,
    Female = 2,
}

internal enum StudentIdType : short
{
    NationalId = 1,
    Iqama = 2,
    Passport = 3,
    Other = 4,
}

/// <summary>Students plan S11. <see cref="Transferred"/> means "left for another school"; a move between the
/// organization's branches keeps the student <see cref="Active"/>.</summary>
internal enum StudentStatus : short
{
    Applicant = 1,
    Active = 2,
    Withdrawn = 3,
    Transferred = 4,
    Graduated = 5,

    /// <summary>The student has not left, and the guardians are kept out for the time being (see <see cref="StudentSuspension"/>). Entered from
    /// <see cref="Active"/>, or by coming back while the suspension stands, and lifted to <see cref="Active"/>.</summary>
    Suspended = 6,
}

internal static class StudentStatuses
{
    /// <summary>For everything but the access of the guardians, a suspended student is at the school like an active one.</summary>
    public static bool IsAtTheSchool(this StudentStatus status) => status is StudentStatus.Active or StudentStatus.Suspended;
}

/// <summary>The four-part name (الاسم الرباعي) in one language; the full name joins the parts that are set.</summary>
internal sealed record FourPartName(string? First, string? Father, string? Grandfather, string? Family)
{
    public const int PartMaxLength = 50;

    public static FourPartName Empty { get; } = new(null, null, null, null);

    public string? Full => string.IsNullOrWhiteSpace(First)
        ? null
        : string.Join(' ', new[] { First, Father, Grandfather, Family }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    public FourPartName Clean() => new(Trim(First), Trim(Father), Trim(Grandfather), Trim(Family));

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The student's passport (registration form, passport copy).</summary>
internal sealed record PassportInfo(string? Number, string? IssuePlace, DateOnly? IssueDate, DateOnly? ExpiryDate)
{
    public static PassportInfo Empty { get; } = new(null, null, null, null);
}

/// <summary>The social research form (استمارة البحث الاجتماعي), student part; kept in full (students plan S5, S13).
/// The family part lives on the family. Health, pregnancy and disability items are left out (medical).</summary>
internal sealed record SocialResearch(
    string? LivesWith,
    int? SiblingOrder,
    string? PreviousEnvironment,
    string? CurrentEnvironment,
    bool? HasFriendsOfSameAge,
    string[]? LeisureActivities,
    string? InterestsAndHobbies,
    string? GuardianObservations,
    string? SocialWorkerObservations,
    string? ResearcherName,
    DateOnly? ResearchDate)
{
    public static SocialResearch Empty { get; } = new(null, null, null, null, null, null, null, null, null, null, null);
}

/// <summary>The Ministry's Noor record as typed by staff (no integration).</summary>
internal sealed record NoorRecord(string? Username, string? EducationOffice, string? StudySystem, string? FileStatus, string? RecordStatus)
{
    public static NoorRecord Empty { get; } = new(null, null, null, null, null);
}

/// <summary>The personal data of a student (students plan, fields.md section 1).</summary>
internal sealed record StudentPersonal(
    FourPartName NameAr,
    FourPartName NameEn,
    StudentGender Gender,
    Guid NationalityId,
    StudentIdType IdType,
    string IdNumber,
    DateOnly? IdIssueDate,
    DateOnly? IdExpiryDate,
    PassportInfo Passport,
    DateOnly DateOfBirth,
    string? BirthCity,
    string? BirthRegion,
    Guid? BirthCountryId,
    string? PrimaryLanguage,
    string? PrimaryLanguageOther,
    string? Race,
    string? Mobile,
    string? HomePhone,
    string? WorkPhone,
    string? Email,
    string? PoBox,
    NationalAddress Address,
    string? PriorSchooling,
    SocialResearch Social,
    NoorRecord Noor,
    string? Notes);

/// <summary>
/// A student of the organization (students plan). Belongs to one branch at a time (<see cref="BranchId"/>; moves
/// are kept as enrolment history). The ID number is required and unique across the system (S12); the student
/// number is <see cref="NumberPrefix"/> + the ID number (S18, F7) and changes with it (G3).
/// </summary>
internal sealed class Student : IAuditable
{
    public const string NumberPrefix = "RA";
    public const int IdNumberMaxLength = 20;
    public const int TextMaxLength = 100;
    public const int NoteMaxLength = 2000;

    private Student()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Holds the ID number, so it stays out of the audit log like it.</summary>
    [AuditIgnore]
    public string StudentNumber { get; private set; } = string.Empty;
    public Guid BranchId { get; private set; }
    public FourPartName NameAr { get; private set; } = FourPartName.Empty;
    public FourPartName NameEn { get; private set; } = FourPartName.Empty;

    /// <summary>Joined <see cref="NameAr"/>, stored for search and sorting.</summary>
    public string FullNameAr { get; private set; } = string.Empty;

    public string? FullNameEn { get; private set; }
    public StudentGender Gender { get; private set; }
    public Guid NationalityId { get; private set; }
    public StudentIdType IdType { get; private set; }

    [AuditIgnore]
    public string IdNumber { get; private set; } = string.Empty;

    public DateOnly? IdIssueDate { get; private set; }
    public DateOnly? IdExpiryDate { get; private set; }

    [AuditIgnore]
    public PassportInfo Passport { get; private set; } = PassportInfo.Empty;

    public DateOnly DateOfBirth { get; private set; }
    public string? BirthCity { get; private set; }
    public string? BirthRegion { get; private set; }
    public Guid? BirthCountryId { get; private set; }
    public string? PrimaryLanguage { get; private set; }
    public string? PrimaryLanguageOther { get; private set; }
    public string? Race { get; private set; }
    public string? PhotoKey { get; private set; }
    public string? Mobile { get; private set; }
    public string? HomePhone { get; private set; }
    public string? WorkPhone { get; private set; }
    public string? Email { get; private set; }
    public string? PoBox { get; private set; }
    public NationalAddress Address { get; private set; } = NationalAddress.Empty;
    public string? PriorSchooling { get; private set; }
    public SocialResearch Social { get; private set; } = SocialResearch.Empty;
    public NoorRecord Noor { get; private set; } = NoorRecord.Empty;
    public Guid? FamilyId { get; private set; }
    public StudentStatus Status { get; private set; }

    /// <summary>When the student left the school: the moment the status was entered. Null while the student has not left, and
    /// for one who left before this was kept. How long the student's data is kept counts from here (masara_docs, ADR 1).</summary>
    public DateTimeOffset? LeftAt { get; private set; }

    /// <summary>The last day of leaving, also after the student came back or applied again. Only told: no period counts from it.</summary>
    public DateTimeOffset? LastLeftAt { get; private set; }

    /// <summary>Was Active or left once, and stays so. An applicant who did is no applicant who never enrolled: their medical records are kept longer.</summary>
    public bool HasAttended { get; private set; }

    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public uint Version { get; private set; }

    public static string NumberFor(string idNumber) => NumberPrefix + idNumber.Trim();

    public static Student Register(Guid branchId, StudentPersonal personal, StudentStatus status, Guid? by, DateTimeOffset now)
    {
        var student = new Student
        {
            Id = Guid.CreateVersion7(),
            BranchId = branchId,
            CreatedAt = now,
            CreatedBy = by,
        };
        student.SetStatus(status, now);
        student.Update(personal);
        student.SetId(personal.IdType, personal.IdNumber);
        return student;
    }

    /// <summary>Everything except the ID number, which changes only through <see cref="SetId"/> (G3).</summary>
    public void Update(StudentPersonal p)
    {
        NameAr = p.NameAr.Clean();
        NameEn = p.NameEn.Clean();
        FullNameAr = NameAr.Full ?? string.Empty;
        FullNameEn = NameEn.Full;
        Gender = p.Gender;
        NationalityId = p.NationalityId;
        IdIssueDate = p.IdIssueDate;
        IdExpiryDate = p.IdExpiryDate;
        Passport = p.Passport with { Number = Trim(p.Passport.Number), IssuePlace = Trim(p.Passport.IssuePlace) };
        DateOfBirth = p.DateOfBirth;
        BirthCity = Trim(p.BirthCity);
        BirthRegion = Trim(p.BirthRegion);
        BirthCountryId = p.BirthCountryId;
        PrimaryLanguage = Trim(p.PrimaryLanguage);
        PrimaryLanguageOther = Trim(p.PrimaryLanguageOther);
        Race = Trim(p.Race);
        Mobile = Trim(p.Mobile);
        HomePhone = Trim(p.HomePhone);
        WorkPhone = Trim(p.WorkPhone);
        Email = Trim(p.Email);
        PoBox = Trim(p.PoBox);
        Address = p.Address.Clean();
        PriorSchooling = Trim(p.PriorSchooling);
        Social = p.Social with { LeisureActivities = p.Social.LeisureActivities is { Length: > 0 } a ? [.. a.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct()] : null };
        Noor = p.Noor;
        Notes = Trim(p.Notes);
    }

    /// <summary>Sets the ID and the student number that follows it.</summary>
    public void SetId(StudentIdType type, string idNumber)
    {
        IdType = type;
        IdNumber = idNumber.Trim();
        StudentNumber = NumberFor(IdNumber);
    }

    public void SetPhoto(string? key) => PhotoKey = key;

    public void SetFamily(Guid? familyId) => FamilyId = familyId;

    /// <summary>Another status of a student who left already does not change when that was, also when it is not known.</summary>
    public void SetStatus(StudentStatus status, DateTimeOffset now)
    {
        if (!HasLeft(status))
        {
            LeftAt = null;
        }
        else if (!HasLeft(Status))
        {
            LeftAt = now;
            LastLeftAt = now;
        }

        HasAttended |= status != StudentStatus.Applicant;
        Status = status;
    }

    /// <summary>Leaves only what says whose the medical records are (masara_docs, ADR 1): the names, the ID and student number, the date of birth, the
    /// gender, the nationality, the branch, the status, when the student left, and whether they were ever at the school.</summary>
    public void EraseRest()
    {
        Update(new StudentPersonal(NameAr, NameEn, Gender, NationalityId, IdType, IdNumber, null, null, PassportInfo.Empty, DateOfBirth, null, null, null, null, null,
            null, null, null, null, null, null, NationalAddress.Empty, null, SocialResearch.Empty, NoorRecord.Empty, null));
        PhotoKey = null;
        FamilyId = null;
        CreatedBy = null;
    }

    public void MoveToBranch(Guid branchId) => BranchId = branchId;

    private static bool HasLeft(StudentStatus status) => status is StudentStatus.Withdrawn or StudentStatus.Transferred or StudentStatus.Graduated;

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>A school the student attended before (admission form "Previous Education"; F6: school, year and average).</summary>
internal sealed class StudentPreviousSchool : IAuditable
{
    public const int NameMaxLength = 200;

    public Guid Id { get; init; }
    public Guid StudentId { get; init; }
    public string SchoolName { get; set; } = string.Empty;
    public string? Location { get; set; }
    public string? CurriculumType { get; set; }
    public string? LicenceNumber { get; set; }

    /// <summary>As written on the certificate, for example <c>1446-1447</c> or <c>2024-2025</c>.</summary>
    public string? Year { get; set; }

    public string? LastGrade { get; set; }

    /// <summary>The year's average in percent, when known (F6).</summary>
    public decimal? Average { get; set; }

    public int Sequence { get; set; }
}
