using Identity.Contracts.Users;
using SharedKernel.People;
using Students.Contracts.Students;
using Students.Domain.Students;

namespace Students.Application.Features.Students;

internal static class StudentMapping
{
    public static NationalAddress ToAddress(this AddressFields? a) => a is null
        ? NationalAddress.Empty
        : new NationalAddress(a.BuildingNumber, a.Street, a.District, a.City, a.PostalCode, a.AdditionalNumber, a.ShortCode, a.UnitNumber);

    public static AddressFields ToFields(this NationalAddress a) =>
        new(a.BuildingNumber, a.Street, a.District, a.City, a.PostalCode, a.AdditionalNumber, a.ShortCode, a.UnitNumber);

    public static FourPartName ToName(this StudentNameInput? n) => n is null ? FourPartName.Empty : new FourPartName(n.First, n.Father, n.Grandfather, n.Family);

    public static StudentNameInput ToInput(this FourPartName n) => new(n.First, n.Father, n.Grandfather, n.Family);

    public static bool TryParse<TEnum>(string? value, out TEnum result)
        where TEnum : struct, Enum =>
        Enum.TryParse(value, ignoreCase: true, out result) && Enum.IsDefined(result) && !int.TryParse(value, out _);

    /// <summary>A value the validator already checked.</summary>
    public static TEnum Parse<TEnum>(string? value)
        where TEnum : struct, Enum =>
        TryParse(value, out TEnum result) ? result : throw new ArgumentException($"Unvalidated {typeof(TEnum).Name}.", nameof(value));

    /// <summary>The domain form of a validated input.</summary>
    public static StudentPersonal ToPersonal(this StudentInput i)
    {
        StudentGender gender = Parse<StudentGender>(i.Gender);
        StudentIdType idType = Parse<StudentIdType>(i.IdType);
        PassportInput p = i.Passport ?? new PassportInput();
        SocialResearchInput s = i.Social ?? new SocialResearchInput();
        NoorInput n = i.Noor ?? new NoorInput();
        return new StudentPersonal(
            i.NameAr.ToName(), i.NameEn.ToName(), gender, i.NationalityId ?? Guid.Empty, idType, i.IdNumber ?? string.Empty,
            i.IdIssueDate, i.IdExpiryDate, new PassportInfo(p.Number, p.IssuePlace, p.IssueDate, p.ExpiryDate),
            i.DateOfBirth ?? default, i.BirthCity, i.BirthRegion, i.BirthCountryId, i.PrimaryLanguage, i.PrimaryLanguageOther, i.Race,
            i.Mobile, i.HomePhone, i.WorkPhone, i.Email, i.PoBox, i.Address.ToAddress(), i.PriorSchooling,
            new SocialResearch(Trim(s.LivesWith), s.SiblingOrder, Trim(s.PreviousEnvironment), Trim(s.CurrentEnvironment), s.HasFriendsOfSameAge,
                s.LeisureActivities is { Count: > 0 } a ? [.. a] : null, Trim(s.InterestsAndHobbies), Trim(s.GuardianObservations),
                Trim(s.SocialWorkerObservations), Trim(s.ResearcherName), s.ResearchDate),
            new NoorRecord(Trim(n.Username), Trim(n.EducationOffice), Trim(n.StudySystem), Trim(n.FileStatus), Trim(n.RecordStatus)),
            i.Notes);
    }

    public static PreviousSchoolItem ToItem(this StudentPreviousSchool p) =>
        new(p.Id, p.SchoolName, p.Location, p.CurriculumType, p.LicenceNumber, p.Year, p.LastGrade, p.Average, p.Sequence);

    public static StudentListItem ToListItem(this Student s) =>
        new(s.Id, s.StudentNumber, s.BranchId, s.FullNameAr, s.FullNameEn, s.Gender.ToString(), s.DateOfBirth, s.NationalityId, s.Status.ToString(), s.PhotoKey != null);

    public static StudentDetails ToDetails(this Student s, IReadOnlyList<PreviousSchoolItem> previousSchools)
    {
        SocialResearch r = s.Social;
        return new StudentDetails(
            s.Id, s.StudentNumber, s.BranchId, s.FullNameAr, s.FullNameEn, s.NameAr.ToInput(), s.NameEn.ToInput(), s.Gender.ToString(),
            s.NationalityId, s.IdType.ToString(), s.IdNumber, s.IdIssueDate, s.IdExpiryDate,
            new PassportInput(s.Passport.Number, s.Passport.IssuePlace, s.Passport.IssueDate, s.Passport.ExpiryDate),
            s.DateOfBirth, s.BirthCity, s.BirthRegion, s.BirthCountryId, s.PrimaryLanguage, s.PrimaryLanguageOther, s.Race, s.PhotoKey != null,
            s.Mobile, s.HomePhone, s.WorkPhone, s.Email, s.PoBox, s.Address.ToFields(), s.PriorSchooling,
            new SocialResearchInput(r.LivesWith, r.SiblingOrder, r.PreviousEnvironment, r.CurrentEnvironment, r.HasFriendsOfSameAge,
                r.LeisureActivities, r.InterestsAndHobbies, r.GuardianObservations, r.SocialWorkerObservations, r.ResearcherName, r.ResearchDate),
            new NoorInput(s.Noor.Username, s.Noor.EducationOffice, s.Noor.StudySystem, s.Noor.FileStatus, s.Noor.RecordStatus),
            s.FamilyId, s.Status.ToString(), s.LeftAt, s.Notes, previousSchools, s.CreatedAt, s.Version);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
