using System.Text.Json;
using System.Text.Json.Serialization;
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

/// <summary>A result as a <see cref="SessionChange"/> keeps it. With its measure: once no session has a result of the objective, that can become
/// another one, and the numbers would say something else.</summary>
internal sealed record KeptResult(Guid ObjectiveId, MeasurementType MeasurementType, string? UnitAr, string? UnitEn, ResultValue Value)
{
    public static KeptResult Of(IepObjective objective, ResultValue value) =>
        new(objective.Id, objective.MeasurementType, objective.UnitAr, objective.UnitEn, value);
}

/// <summary>The whole record of a session, as a <see cref="SessionChange"/> keeps it.</summary>
internal sealed record KeptRecord(SessionDetails Details, IReadOnlyList<KeptResult> Results)
{
    /// <param name="session">With its results.</param>
    /// <param name="objectives">Those of the IEP.</param>
    public static KeptRecord Of(Session session, IReadOnlyCollection<IepObjective> objectives) => new(
        session.Details, [.. session.Results.Select(r => KeptResult.Of(objectives.Single(o => o.Id == r.ObjectiveId), r.Value))]);

    /// <summary>What it still needs to be that of a Complete session.</summary>
    public IReadOnlyList<SessionGap> MissingParts() => Session.MissingIn(Results.Count, Details.HeldDate, Details.ActualMinutes);

    /// <summary>It with this edit.</summary>
    public KeptRecord With(RecordEdit edit) => new(
        edit.Details,
        [
            .. Results.Where(r => edit.Results.All(e => e.Objective.Id != r.ObjectiveId)),
            .. edit.Results.Where(e => e.Value != ResultValue.Blank).Select(e => KeptResult.Of(e.Objective, e.Value)),
        ]);

    /// <summary>What makes this of the record that the session has.</summary>
    /// <param name="session">With its results.</param>
    /// <param name="objectives">Those of the IEP.</param>
    public RecordEdit EditOf(Session session, IReadOnlyCollection<IepObjective> objectives) => new(
        Details,
        [
            .. from o in objectives
               let next = Results.SingleOrDefault(r => r.ObjectiveId == o.Id)?.Value ?? ResultValue.Blank
               where next != session.ValueOf(o.Id)
               select new ResultEdit(o, next),
        ]);
}

/// <summary>Stored and sent by name.</summary>
internal enum SessionChangeStatus
{
    /// <summary>Somebody proposed it. The record counts as it was.</summary>
    Waiting,
    Accepted,
    Rejected,

    /// <summary>A Supervisor made it, so nobody had to decide.</summary>
    Applied,
}

/// <summary>A change of a Complete session, with the record before and after it (glossary: Proposed change). It is never deleted, whatever became of it.
/// Not audited, for the reasons of <see cref="Session"/>.</summary>
internal sealed class SessionChange
{
    /// <summary>The enums stand by name, as in the columns.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private SessionChange()
    {
    }

    public Guid Id { get; private set; }
    public Guid SessionId { get; private set; }
    public SessionChangeStatus Status { get; private set; }

    /// <summary>Who proposed it, or the Supervisor who made it.</summary>
    public Guid MadeBy { get; private set; }
    public DateTimeOffset MadeAt { get; private set; }

    /// <summary>Why the record is to change.</summary>
    public string Reason { get; private set; } = string.Empty;

    /// <summary>JSON of a <see cref="KeptRecord"/>, like <see cref="After"/>.</summary>
    public string Before { get; private set; } = "{}";
    public string After { get; private set; } = "{}";

    /// <summary>Null when nobody decided: it waits, was made by a Supervisor, or was rejected by the system.</summary>
    public Guid? DecidedBy { get; private set; }

    /// <summary>Null while it waits, and when nobody had to decide.</summary>
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? RejectReason { get; private set; }

    /// <summary>In place of the reason, when the system rejected it.</summary>
    public SystemRejection? RejectCode { get; private set; }

    /// <param name="status">Waiting, or Applied when who makes it may change the session at once.</param>
    public static SessionChange Of(
        Guid sessionId, SessionChangeStatus status, KeptRecord before, KeptRecord after, string reason, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SessionId = sessionId,
        Status = status,
        MadeBy = by,
        MadeAt = now,
        Reason = reason,
        Before = JsonSerializer.Serialize(before, Json),
        After = JsonSerializer.Serialize(after, Json),
    };

    public KeptRecord ReadBefore() => JsonSerializer.Deserialize<KeptRecord>(Before, Json)!;

    public KeptRecord ReadAfter() => JsonSerializer.Deserialize<KeptRecord>(After, Json)!;

    public void Accept(Guid by, DateTimeOffset now) => (Status, DecidedBy, DecidedAt) = (SessionChangeStatus.Accepted, by, now);

    public void Reject(string reason, Guid by, DateTimeOffset now) =>
        (Status, RejectReason, DecidedBy, DecidedAt) = (SessionChangeStatus.Rejected, reason, by, now);

    /// <summary>By the system, because the IEP ended while it waited.</summary>
    public void RejectAsEnded(DateTimeOffset now) =>
        (Status, RejectCode, DecidedAt) = (SessionChangeStatus.Rejected, SystemRejection.IepEnded, now);
}
