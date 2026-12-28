using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

/// <summary>Something about a student that waits for the caller.</summary>
/// <param name="Kind">In the group that waits for a decision:
/// <c>Referral</c>, <c>DiagnosisToApprove</c>, <c>GuardianUpload</c>, <c>DraftIep</c>, <c>PendingObjective</c>, <c>Suggestion</c>, <c>ToReassign</c>
/// (objectives or sessions of somebody without access), <c>SessionChange</c>, <c>NeedsRescheduling</c> (a session whose day can no longer hold), <c>RuleMet</c>,
/// <c>ReportToPublish</c> and <c>OverdueConversation</c>.
/// In the group that is worth a look: <c>NoImprovement</c>, <c>NoSession</c>, <c>CheckDue</c>, <c>SessionLeftOpen</c>, <c>IepEnding</c> (in the notice period, or
/// after its end date), <c>ReDiagnosisDue</c> and <c>ReviewDate</c> (of an Under observation outcome).</param>
/// <param name="BranchId">The branch that the student is in now.</param>
/// <param name="Since">The day since which it waits, in that branch.</param>
/// <param name="SubjectId">What the kind is about: a referral, an upload, an educational diagnosis, an IEP, a suggestion, a session, a report or a conversation. An
/// objective for <c>PendingObjective</c>, <c>RuleMet</c>, <c>NoImprovement</c>, <c>NoSession</c> and <c>CheckDue</c>. The student for
/// <c>ReDiagnosisDue</c>.</param>
/// <param name="IepId">Null for what comes from the diagnosis or a conversation.</param>
/// <param name="Objective">What the objective says that the student does, when <paramref name="SubjectId"/> is one: a student can have several that wait. Null for
/// everything else. No result is in it.</param>
public sealed record AttentionItem(string Kind, IepStudent Student, Guid BranchId, DateOnly Since, Guid SubjectId, Guid? IepId, IepText? Objective);

/// <summary>What waits for one person (glossary: Attention list), in its two groups. In each the one that waits longest comes first.</summary>
public sealed record AttentionList(IReadOnlyList<AttentionItem> WaitsForDecision, IReadOnlyList<AttentionItem> WorthALook);

/// <summary>Everything that waits for the Supervisors, for a Supervisor in their branches and the Head Supervisor in every one. Nobody else has such a list: 403.</summary>
/// <param name="BranchId">One of these branches; null for all of them.</param>
public sealed record GetAttentionListQuery(Guid? BranchId) : IQuery<AttentionList>;

/// <summary>What waits for the caller as a care team member: <c>NoImprovement</c>, <c>NoSession</c> and <c>CheckDue</c> of the objectives that they are responsible
/// for. Empty for everybody else.</summary>
public sealed record GetMyAttentionListQuery : IQuery<AttentionList>;
