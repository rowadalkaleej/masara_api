using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Domain.Sessions;

/// <summary>The help that the student got (glossary: Help given). It does not change the result. Stored and sent by name.</summary>
internal enum HelpGiven
{
    NoHelp,
    Gestural,
    Verbal,
    Visual,
    Modelling,
    Physical,
}

/// <summary>Why the caller records no result for an objective. Sent by name.</summary>
internal enum ResultRefusal
{
    /// <summary>Somebody else is responsible for it.</summary>
    NotYours,
    Pending,
    Mastered,
    Stopped,
    NoResponsible,

    /// <summary>It is Mastered, and the session was held before the day of its follow-up check.</summary>
    BeforeCheck,
}

/// <summary>What somebody records for an objective: a score, a quantity, or correct answers and attempts. 0 is a result.</summary>
/// <param name="Score">Only of a rating: 0 to 10.</param>
/// <param name="Quantity">Only of a quantity, in the unit of the objective.</param>
/// <param name="Correct">Only of a percent, like <paramref name="Attempts"/>.</param>
/// <param name="Help">Not of a rating, whose score says it.</param>
internal sealed record ResultValue(int? Score, decimal? Quantity, int? Correct, int? Attempts, HelpGiven? Help, string? Note)
{
    /// <summary>Nothing at all: the objective was not worked on. A note or the help alone is not blank, and no result either.</summary>
    public static readonly ResultValue Blank = new(null, null, null, null, null, null);

    /// <summary>The correct answers of the attempts, with at most two decimals; null for another measure.</summary>
    public decimal? ToPercentage() => Correct is { } correct && Attempts is { } attempts ? decimal.Round(100m * correct / attempts, 2) : null;

    /// <summary>The result as one number in the measure of the objective, not rounded. A blank one has none.</summary>
    public decimal ToNumber() => Score ?? Quantity ?? 100m * Correct!.Value / Attempts!.Value;

    /// <summary>Why this is no result of the objective; null when it is one.</summary>
    public Error? RefusalFor(IepObjective objective)
    {
        bool fits = objective.MeasurementType switch
        {
            MeasurementType.Rating => this is { Score: not null, Quantity: null, Correct: null, Attempts: null },
            MeasurementType.Quantity => this is { Score: null, Quantity: not null, Correct: null, Attempts: null },
            _ => this is { Score: null, Quantity: null, Correct: not null, Attempts: not null },
        };
        return !fits ? IepErrors.ResultWrongMeasure(objective.Id)
            : objective.MeasurementType == MeasurementType.Rating && Help is not null ? IepErrors.ResultHelpOnRating(objective.Id)
            : null;
    }
}

/// <summary>The one result of an objective in a session: only totals, never each attempt. An objective without one was not worked on. Not audited: the
/// content of a Draft is for few, and the audit log has other readers.</summary>
internal sealed class SessionResult
{
    private SessionResult()
    {
    }

    public Guid SessionId { get; private set; }
    public Guid ObjectiveId { get; private set; }

    /// <summary>That of the objective, which keeps it from the first result on. With it the database can check the shape.</summary>
    public MeasurementType MeasurementType { get; private set; }
    public int? Score { get; private set; }
    public decimal? Quantity { get; private set; }
    public int? Correct { get; private set; }
    public int? Attempts { get; private set; }
    public HelpGiven? HelpGiven { get; private set; }
    public string? Note { get; private set; }

    /// <summary>It is the follow-up check of this mastery of the objective (<see cref="IepObjective.MasteryNumber"/>), and stays that once the objective is
    /// reopened. Null for a normal result.</summary>
    public int? CheckOfMastery { get; private set; }

    public ResultValue Value => new(Score, Quantity, Correct, Attempts, HelpGiven, Note);

    /// <summary>That of a Mastered objective is its follow-up check: it takes no other new result.</summary>
    public static SessionResult Of(Guid sessionId, IepObjective objective, ResultValue value)
    {
        SessionResult result = new()
        {
            SessionId = sessionId,
            ObjectiveId = objective.Id,
            MeasurementType = objective.MeasurementType,
            CheckOfMastery = objective.Status == IepObjectiveStatus.Mastered ? objective.MasteryNumber : null,
        };
        result.Take(value);
        return result;
    }

    public void Take(ResultValue value) =>
        (Score, Quantity, Correct, Attempts, HelpGiven, Note) = (value.Score, value.Quantity, value.Correct, value.Attempts, value.Help, value.Note);
}
