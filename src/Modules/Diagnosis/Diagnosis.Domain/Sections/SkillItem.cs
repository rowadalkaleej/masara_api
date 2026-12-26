namespace Diagnosis.Domain.Sections;

/// <summary>One skill item of a diagnosis section, as the section results read it.</summary>
/// <param name="Checklists">One place for each checklist it is on. Null for an item that came from no checklist.</param>
internal sealed record SkillItem(
    Guid Id, SkillItemAnswer Answer, int? AgeFromMonths = null, int? AgeToMonths = null, IReadOnlyList<ChecklistPlace>? Checklists = null)
{
    /// <summary>The one it counts in, once however many checklists it is on. Null for an item that came from none.</summary>
    public Guid? SkillAreaId => Checklists is [ChecklistPlace first, ..] ? first.SkillAreaId : null;

    /// <summary>An item for younger children still counts, so only the first age matters.</summary>
    public bool IsAbove(int ageInMonths) => AgeFromMonths > ageInMonths;
}

/// <param name="Section">What tells the sections of the checklist apart.</param>
/// <param name="Position">Gives the sections of a checklist their order, also when another checklist moved the item.</param>
internal sealed record ChecklistPlace(Guid ChecklistId, string Section, Guid SkillAreaId, int Position = 0);

/// <summary>Stored by name.</summary>
internal enum YesNoAnswer
{
    Yes,
    No,
    NotAssessed,
}

/// <summary>The type of a skill item together with its answer, so that an answer always fits its type. The answer is null
/// until the item is answered.</summary>
internal abstract record SkillItemAnswer
{
    private SkillItemAnswer()
    {
    }

    /// <summary>What the answer counts for in a percentage. Null when it is left out: unanswered or not assessed.</summary>
    public abstract decimal? Percentage { get; }

    public abstract bool IsWeak(int weakPointLine);

    internal sealed record Rating : SkillItemAnswer
    {
        public Rating(int? score)
        {
            if (score is < 0 or > 10)
            {
                throw new ArgumentOutOfRangeException(nameof(score), score, "A rating is from 0 to 10.");
            }

            Score = score;
        }

        public int? Score { get; }

        public override decimal? Percentage => Score * 10;

        public override bool IsWeak(int weakPointLine) => Score < weakPointLine;
    }

    internal sealed record Quantity(decimal Target, bool HigherIsBetter, decimal? Value) : SkillItemAnswer
    {
        public override decimal? Percentage => Value is null ? null : MissesTarget ? 0 : 100;

        private bool MissesTarget => HigherIsBetter ? Value < Target : Value > Target;

        public override bool IsWeak(int weakPointLine) => MissesTarget;
    }

    internal sealed record YesNo(YesNoAnswer? Answer) : SkillItemAnswer
    {
        public override decimal? Percentage => Answer switch
        {
            YesNoAnswer.Yes => 100,
            YesNoAnswer.No => 0,
            _ => null,
        };

        public override bool IsWeak(int weakPointLine) => Answer == YesNoAnswer.No;
    }
}
