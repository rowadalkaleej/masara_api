using Iep.Domain.Ieps;

namespace Iep.Domain.Sessions;

/// <summary>What the record of a session says beside its results.</summary>
/// <param name="HeldDate">Null while nobody said it, like <paramref name="ActualMinutes"/>.</param>
/// <param name="InternalNote">For the staff.</param>
internal sealed record SessionDetails(DateOnly? HeldDate, int? ActualMinutes, string? SessionNote, string? InternalNote);

/// <summary>Another result of an objective than it has in the session.</summary>
/// <param name="Value"><see cref="ResultValue.Blank"/> to clear it.</param>
internal sealed record ResultEdit(IepObjective Objective, ResultValue Value);

/// <summary>What somebody makes of the record of a session.</summary>
/// <param name="Details">All of them, also those that stay.</param>
/// <param name="Results">Only those that change.</param>
internal sealed record RecordEdit(SessionDetails Details, IReadOnlyList<ResultEdit> Results);
