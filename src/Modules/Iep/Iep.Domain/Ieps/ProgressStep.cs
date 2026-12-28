namespace Iep.Domain.Ieps;

/// <summary>How far the student is on an objective, in a word for the guardians. Stored and sent by name.</summary>
internal enum ProgressWord
{
    JustStarting,
    Progressing,
    CloseToMastery,

    /// <summary>Only when a Supervisor confirmed it.</summary>
    Mastered,
}

/// <summary>The word, and how many of the five steps of the bar are filled. The guardians read it in place of the percent.</summary>
/// <param name="Steps">Null when nobody knows how far it is, because the objective has no baseline or no target: then there is no bar.</param>
internal sealed record ProgressStep(ProgressWord Word, int? Steps)
{
    /// <summary>The fifth step is that of a Mastered objective. Any other one has four at most, whatever its sessions say, also when its mastery rule is
    /// met.</summary>
    /// <param name="percent">Not rounded, as <see cref="ObjectiveProgress.Percent"/>.</param>
    public static ProgressStep Of(IepObjectiveStatus status, decimal? percent) => status == IepObjectiveStatus.Mastered
        ? new(ProgressWord.Mastered, 5)
        : percent switch
        {
            null => new(ProgressWord.Progressing, null),
            < 40 => new(ProgressWord.JustStarting, 1),
            < 60 => new(ProgressWord.Progressing, 2),
            < 80 => new(ProgressWord.Progressing, 3),
            _ => new(ProgressWord.CloseToMastery, 4),
        };
}
