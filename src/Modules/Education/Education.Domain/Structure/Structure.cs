using Education.Domain.Calendar;
using SharedKernel;

namespace Education.Domain.Structure;

/// <summary>Whether a structure definition may be used for new assignments (v2:BR-020). Never a delete.</summary>
internal enum StructureStatus
{
    Active = 0,
    Inactive = 1,
}

/// <summary>The unit of a program's duration.</summary>
internal enum DurationUnit
{
    Weeks = 0,
    Months = 1,
    Years = 2,
}

/// <summary>How a subject's results are written (students plan S14): A term averages with credit hours and points,
/// B obtained and weighted marks, C mastery levels per term period. Set on the grade, overridden by a programme,
/// then by a grade subject (F5, G4).</summary>
internal enum ResultLayout : short
{
    TermAverages = 1,
    WeightedMarks = 2,
    MasteryLevels = 3,
}

/// <summary>
/// The common part of Education's global definitions (one set for every branch): stages, grades, subjects and
/// programs. Each concrete type has its own table (EF Core TPC: table per concrete type); this class holds the
/// shared rules (D2 code, names, order, status). Never hard-deleted once anything refers to it (v2:BR-023).
/// </summary>
internal abstract class EducationDefinition : IAuditable
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;

    public Guid Id { get; protected set; }

    /// <summary>Upper-case, unique per type, immutable (decision D2).</summary>
    public string Code { get; protected set; } = string.Empty;

    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }

    /// <summary>Display order among siblings (same type and, for grades, same stage), 1…n.</summary>
    public int Sequence { get; private set; }

    public StructureStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; protected set; }
    public Guid? CreatedBy { get; protected set; }

    /// <summary>PostgreSQL <c>xmin</c>, the <c>If-Match</c> token.</summary>
    public uint Version { get; private set; }

    public bool IsActive => Status == StructureStatus.Active;

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    protected void Init(Guid id, string code, int sequence, DateTimeOffset now, Guid? by)
    {
        Id = id;
        Code = NormalizeCode(code);
        Sequence = sequence;
        Status = StructureStatus.Active;
        CreatedAt = now;
        CreatedBy = by;
    }

    /// <summary>Sets names and descriptions; returns whether anything changed.</summary>
    internal bool SetNames(string nameAr, string nameEn, string? descriptionAr, string? descriptionEn)
    {
        string ar = nameAr.Trim();
        string en = nameEn.Trim();
        string? dAr = Text.Optional(descriptionAr);
        string? dEn = Text.Optional(descriptionEn);
        bool changed = NameAr != ar || NameEn != en || DescriptionAr != dAr || DescriptionEn != dEn;
        NameAr = ar;
        NameEn = en;
        DescriptionAr = dAr;
        DescriptionEn = dEn;
        return changed;
    }

    internal void SetSequence(int sequence) => Sequence = sequence;

    internal void SetStatus(StructureStatus status) => Status = status;
}

/// <summary>An educational stage (FR-EDU-020), with an optional recommended age range in months.</summary>
internal sealed class Stage : EducationDefinition
{
    public const int AgeMaxMonthsLimit = 360;

    private Stage()
    {
    }

    public int? AgeMinMonths { get; private set; }
    public int? AgeMaxMonths { get; private set; }

    internal static Stage Create(Guid id, string code, int sequence, DateTimeOffset now, Guid? by)
    {
        var stage = new Stage();
        stage.Init(id, code, sequence, now, by);
        return stage;
    }

    internal void SetAges(int? min, int? max)
    {
        AgeMinMonths = min;
        AgeMaxMonths = max;
    }
}

/// <summary>A grade of a stage (FR-EDU-030). It moves to another stage only while nothing references it.</summary>
internal sealed class Grade : EducationDefinition
{
    private Grade()
    {
    }

    public Guid StageId { get; private set; }

    /// <summary>The grade's default result layout (null: term averages).</summary>
    public ResultLayout? ResultLayout { get; private set; }

    internal void SetResultLayout(ResultLayout? layout) => ResultLayout = layout;

    internal static Grade Create(Guid id, Guid stageId, string code, int sequence, DateTimeOffset now, Guid? by)
    {
        var grade = new Grade { StageId = stageId };
        grade.Init(id, code, sequence, now, by);
        return grade;
    }

    internal void MoveTo(Guid stageId, int sequence)
    {
        StageId = stageId;
        SetSequence(sequence);
    }
}

/// <summary>An academic subject (FR-EDU-040).</summary>
internal sealed class Subject : EducationDefinition
{
    private Subject()
    {
    }

    internal static Subject Create(Guid id, string code, int sequence, DateTimeOffset now, Guid? by)
    {
        var subject = new Subject();
        subject.Init(id, code, sequence, now, by);
        return subject;
    }
}

/// <summary>A professional specialization a teacher holds or a programme needs (معلم تربية خاصة …). Moved from the
/// Catalog in Diagnosis v2 step 1 (O2).</summary>
internal sealed class Specialization : EducationDefinition
{
    private Specialization()
    {
    }

    internal static Specialization Create(Guid id, string code, int sequence, DateTimeOffset now, Guid? by)
    {
        var specialization = new Specialization();
        specialization.Init(id, code, sequence, now, by);
        return specialization;
    }
}

/// <summary>
/// A specialized program (FR-EDU-050). Its stages, grades, subjects and specializations are join rows with foreign
/// keys; its diagnosis categories are join rows checked through the directory (another schema). <see cref="Links"/>
/// mirrors all five sets as JSON so the History tab shows link changes as old → new.
/// </summary>
internal sealed class Program : EducationDefinition
{
    public const int TextMaxLength = 4000;
    public const int DurationMin = 1;
    public const int DurationMax = 120;

    private Program()
    {
    }

    public string? ObjectivesAr { get; private set; }
    public string? ObjectivesEn { get; private set; }
    public string? EligibilityAr { get; private set; }
    public string? EligibilityEn { get; private set; }
    public int? DurationValue { get; private set; }
    public DurationUnit? DurationUnit { get; private set; }

    /// <summary>Overrides the grade's result layout for the programme's students (null: inherit).</summary>
    public ResultLayout? ResultLayout { get; private set; }

    internal void SetResultLayout(ResultLayout? layout) => ResultLayout = layout;

    /// <summary>Audited mirror of the link rows: <c>{ "diagnosisCategories": [ids…], … }</c>, sorted.</summary>
    public string Links { get; private set; } = "{}";

    internal static Program Create(Guid id, string code, int sequence, DateTimeOffset now, Guid? by)
    {
        var program = new Program();
        program.Init(id, code, sequence, now, by);
        return program;
    }

    internal void SetDetails(string? objectivesAr, string? objectivesEn, string? eligibilityAr, string? eligibilityEn, int? durationValue, DurationUnit? durationUnit)
    {
        ObjectivesAr = Text.Optional(objectivesAr);
        ObjectivesEn = Text.Optional(objectivesEn);
        EligibilityAr = Text.Optional(eligibilityAr);
        EligibilityEn = Text.Optional(eligibilityEn);
        DurationValue = durationValue;
        DurationUnit = durationValue is null ? null : durationUnit;
    }

    internal bool SetLinks(string links)
    {
        bool changed = Links != links;
        Links = links;
        return changed;
    }
}

/// <summary>A stage a program covers.</summary>
internal sealed class ProgramStage
{
    public Guid ProgramId { get; init; }
    public Guid StageId { get; init; }
}

/// <summary>A grade a program covers.</summary>
internal sealed class ProgramGrade
{
    public Guid ProgramId { get; init; }
    public Guid GradeId { get; init; }
}

/// <summary>A subject a program covers.</summary>
internal sealed class ProgramSubject
{
    public Guid ProgramId { get; init; }
    public Guid SubjectId { get; init; }
}

/// <summary>A diagnosis category a program serves (O3; id checked through the directory, Diagnosis schema).</summary>
internal sealed class ProgramDiagnosisCategory
{
    public Guid ProgramId { get; init; }
    public Guid DiagnosisCategoryId { get; init; }
}

/// <summary>A specialization a program needs.</summary>
internal sealed class ProgramSpecialization
{
    public Guid ProgramId { get; init; }
    public Guid SpecializationId { get; init; }
}

/// <summary>A diagnosis category a group serves (O3; id checked through the directory, Diagnosis schema).</summary>
internal sealed class GroupDiagnosisCategory
{
    public Guid GroupId { get; init; }
    public Guid DiagnosisCategoryId { get; init; }
}
