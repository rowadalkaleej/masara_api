using SharedKernel;
using SharedKernel.People;

namespace Students.Domain.Families;

/// <summary>How a guardian is related to the student (F4). Stored as a small integer; the API uses the names.</summary>
internal enum GuardianRelation : short
{
    Father = 1,
    Mother = 2,
    Grandfather = 3,
    Grandmother = 4,
    Uncle = 5,
    Aunt = 6,
    Brother = 7,
    Sister = 8,
    Other = 9,
}

internal static class GuardianRelations
{
    /// <summary>The degree of relation filled from the relation (F4): 1 parents, 2 grandparents and brothers and
    /// sisters, 3 uncles and aunts; <see langword="null"/> for <see cref="GuardianRelation.Other"/> (typed by staff).</summary>
    public static int? DegreeOf(GuardianRelation relation) => relation switch
    {
        GuardianRelation.Father or GuardianRelation.Mother => 1,
        GuardianRelation.Grandfather or GuardianRelation.Grandmother or GuardianRelation.Brother or GuardianRelation.Sister => 2,
        GuardianRelation.Uncle or GuardianRelation.Aunt => 3,
        _ => null,
    };

    public static bool IsParent(GuardianRelation relation) => relation is GuardianRelation.Father or GuardianRelation.Mother;
}

/// <summary>
/// A guardian of a student (students plan, <c>student_guardians</c>): a user with the Parent role (S2). Only
/// guardians are recorded (F4). A guardian who is not the father or mother always has access; a deceased one never
/// has. Exactly one guardian of a student is primary (S6), and the primary is always a legal guardian.
/// </summary>
internal sealed class StudentGuardian : IAuditable
{
    public const int RelationOtherMaxLength = 100;

    private StudentGuardian()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid UserId { get; private set; }
    public GuardianRelation Relation { get; private set; }
    public string? RelationOther { get; private set; }
    public int KinshipDegree { get; private set; }
    public bool HasAccess { get; private set; }
    public bool IsPrimary { get; private set; }
    public bool IsLegalGuardian { get; private set; }
    public bool IsEmergencyContact { get; private set; }
    public bool? LivesWithStudent { get; private set; }
    public bool IsAlive { get; private set; }
    public int Priority { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint Version { get; private set; }

    public static StudentGuardian Link(Guid studentId, Guid userId, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), StudentId = studentId, UserId = userId, CreatedAt = now, IsAlive = true };

    /// <summary>Applies the link fields with the F4 rules; <paramref name="degree"/> is used only for
    /// <see cref="GuardianRelation.Other"/>.</summary>
    public void Set(GuardianRelation relation, string? relationOther, int? degree, bool hasAccess, bool isLegalGuardian,
        bool isEmergencyContact, bool? livesWithStudent, bool isAlive, int priority)
    {
        Relation = relation;
        RelationOther = relation == GuardianRelation.Other && !string.IsNullOrWhiteSpace(relationOther) ? relationOther.Trim() : null;
        KinshipDegree = GuardianRelations.DegreeOf(relation) ?? degree ?? 4;
        IsAlive = isAlive;
        HasAccess = isAlive && (hasAccess || !GuardianRelations.IsParent(relation));
        IsLegalGuardian = isLegalGuardian || IsPrimary;
        IsEmergencyContact = isEmergencyContact;
        LivesWithStudent = livesWithStudent;
        Priority = priority;
    }

    public void SetPrimary(bool primary)
    {
        IsPrimary = primary;
        IsLegalGuardian |= primary;
    }
}

/// <summary>
/// A family (students plan S3): the students whose <c>FamilyId</c> is this family are its members (only students at
/// the school). The family part of the social research form lives here.
/// </summary>
internal sealed class Family : IAuditable
{
    public const int CardNumberMaxLength = 30;
    public const int TextMaxLength = 100;

    private Family()
    {
    }

    public Guid Id { get; private set; }
    public string? FamilyCardNumber { get; private set; }
    public Guid? HeadUserId { get; private set; }
    public NationalAddress Address { get; private set; } = NationalAddress.Empty;
    public int? MembersCount { get; private set; }
    public int? SonsCount { get; private set; }
    public int? DaughtersCount { get; private set; }
    public string? HousingType { get; private set; }
    public string? IncomeLevel { get; private set; }
    public bool? ParentsRelated { get; private set; }
    public string? ParentsRelationText { get; private set; }
    public bool? HasFamilyProblems { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint Version { get; private set; }

    public static Family Start(Guid? headUserId, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), HeadUserId = headUserId, CreatedAt = now };

    public void Update(string? cardNumber, Guid? headUserId, NationalAddress address, int? members, int? sons, int? daughters,
        string? housing, string? income, bool? parentsRelated, string? parentsRelationText, bool? hasProblems)
    {
        FamilyCardNumber = Trim(cardNumber);
        HeadUserId = headUserId;
        Address = address.Clean();
        MembersCount = members;
        SonsCount = sons;
        DaughtersCount = daughters;
        HousingType = Trim(housing);
        IncomeLevel = Trim(income);
        ParentsRelated = parentsRelated;
        ParentsRelationText = parentsRelated == true ? Trim(parentsRelationText) : null;
        HasFamilyProblems = hasProblems;
    }

    public void SetHead(Guid? userId) => HeadUserId = userId;

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// A brother or sister who is not in the same family record (S4), for example one shared parent. Stored once with
/// the smaller id first and read both ways; the word (brother or sister) comes from the other student's gender.
/// </summary>
internal sealed class StudentRelative : IAuditable
{
    public Guid StudentId { get; init; }
    public Guid RelativeStudentId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Ordered as PostgreSQL orders uuids (their text), so the check constraint holds.</summary>
    public static StudentRelative Between(Guid a, Guid b, DateTimeOffset now) => string.CompareOrdinal(a.ToString(), b.ToString()) < 0
        ? new StudentRelative { StudentId = a, RelativeStudentId = b, CreatedAt = now }
        : new StudentRelative { StudentId = b, RelativeStudentId = a, CreatedAt = now };
}
