using SharedKernel.People;

namespace Identity.Domain.Users;

/// <summary>The kind of identity document a number belongs to. Stored as a small integer; the API uses the names.</summary>
internal enum IdDocumentType : short
{
    NationalId = 1,
    Iqama = 2,
    Passport = 3,
    Other = 4,
}

/// <summary>
/// Person fields every user may carry, added for parents (students plan S2: parents are users like teachers): the
/// four-part name in Arabic and English, nationality, ID document dates, employer, education level, extra phones
/// and the national address. Nationality and education level are ids of the Students module's lists.
/// </summary>
internal sealed record PersonDetails(
    string? FirstNameAr,
    string? FatherNameAr,
    string? GrandfatherNameAr,
    string? FamilyNameAr,
    string? FirstNameEn,
    string? FatherNameEn,
    string? GrandfatherNameEn,
    string? FamilyNameEn,
    Guid? NationalityId,
    IdDocumentType? IdType,
    DateOnly? IdIssueDate,
    DateOnly? IdExpiryDate,
    string? Employer,
    Guid? EducationLevelId,
    string? AlternatePhone,
    string? HomePhone,
    string? WorkPhone,
    NationalAddress? Address);
