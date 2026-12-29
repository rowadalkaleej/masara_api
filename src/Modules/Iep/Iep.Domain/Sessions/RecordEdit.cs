using Iep.Domain.Ieps;

namespace Iep.Domain.Sessions;

/// <summary>What the record of a session says beside its results.</summary>
/// <param name="HeldDate">Null while nobody said it, like <paramref name="ActualMinutes"/>.</param>
/// <param name="InternalNote">For the staff.</param>
internal sealed record SessionDetails(DateOnly? HeldDate, int? ActualMinutes, string? SessionNote, string? InternalNote);

/// <summary>Another result of an objective than it has in the session.</summary>
/// <param name="Value"><see cref="ResultValue.Blank"/> to clear it.</param>
/// <param name="CheckOfMastery">As on <see cref="SessionResult"/>: that of the result that the session has, or else what a new one is.</param>
internal sealed record ResultEdit(IepObjective Objective, ResultValue Value, int? CheckOfMastery)
{
    /// <summary>What somebody enters now. A new result of a Mastered objective is its follow-up check: it takes no other.</summary>
    /// <param name="session">With its results.</param>
    public static ResultEdit Of(Session session, IepObjective objective, ResultValue value) =>
        new(objective, value, session.ResultOf(objective.Id) is { } has ? has.CheckOfMastery : objective.CurrentMastery);
}

/// <summary>What somebody makes of the record of a session.</summary>
/// <param name="Details">All of them, also those that stay.</param>
/// <param name="Results">Only those that change, like the answers.</param>
/// <param name="Answers">None on a Complete session, whose answers stay.</param>
internal sealed record RecordEdit(SessionDetails Details, IReadOnlyList<ResultEdit> Results, IReadOnlyList<AnswerEdit> Answers);
