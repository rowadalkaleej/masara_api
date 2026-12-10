namespace Diagnosis.Domain;

/// <summary>Who answers a metric (E1).</summary>
internal enum Respondent
{
    Staff,
    Parent,
    Both,
}

/// <summary>The status of a student's diagnosis (DX5).</summary>
internal enum DiagnosisStatus
{
    Suspected,
    UnderAssessment,
    Confirmed,
    RuledOut,
    NoLongerApplies,
}

/// <summary>What an evaluation type is for (revision 2, C1): the system's rules read this, never the type's name.
/// Initial = required (approved) before an IEP (E3); Review = started when an IEP review is due (E5).</summary>
internal enum EvaluationPurpose
{
    Initial,
    Review,
    Other,
}

internal enum EvaluationStatus
{
    InProgress,
    Submitted,
    Approved,
    Cancelled,
}

internal enum SectionStatus
{
    Open,
    Submitted,
    Returned,
}

internal enum ResultState
{
    Scored,
    NotAssessed,
    NotApplicable,
}

/// <summary>The supervisor's decision on a weak point (R7).</summary>
internal enum WeakPointDecision
{
    AddToIep,
    Monitor,
    NoAction,
}

/// <summary>What the parents see of an approved evaluation (E6).</summary>
internal enum ParentVisibility
{
    None,
    Summary,
    SummaryAndPoints,
}

internal static class Enums
{
    /// <summary>Parses an enum name (case-insensitive), refusing numbers.</summary>
    public static bool TryParse<T>(string? value, out T result) where T : struct, Enum
    {
        result = default;
        return !string.IsNullOrWhiteSpace(value) && !char.IsDigit(value.Trim()[0]) && Enum.TryParse(value.Trim(), ignoreCase: true, out result)
            && Enum.IsDefined(result);
    }
}
