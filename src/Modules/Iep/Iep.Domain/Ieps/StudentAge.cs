namespace Iep.Domain.Ieps;

/// <summary>The age that Age ranges are compared with, counted as in the Diagnosis module.</summary>
internal static class StudentAge
{
    /// <summary>Whole months only. Someone born on the 31st is a month older on the 31st, or on the 1st after a shorter
    /// month.</summary>
    public static int InMonths(DateOnly born, DateOnly on) =>
        (on.Year - born.Year) * 12 + on.Month - born.Month - (on.Day < born.Day ? 1 : 0);
}
