using Iep.Contracts.Ieps;

namespace Iep.Application.Features.Attention;

/// <summary>What the rows of the branch overview are narrowed by. The names are sent, and this is their order.</summary>
internal enum OverviewKind
{
    ToApprove,
    Mastery,
    Reports,
    Sessions,
    Conversations,
    Dates,
}

/// <summary>Makes one row for each student of an attention list.</summary>
internal static class OverviewRows
{
    /// <param name="attentionKind">The name of an <see cref="AttentionKind"/>.</param>
    public static OverviewKind KindOf(string attentionKind) => Enum.Parse<AttentionKind>(attentionKind) switch
    {
        AttentionKind.Referral or AttentionKind.GuardianUpload or AttentionKind.DiagnosisToApprove or AttentionKind.DraftIep or AttentionKind.PendingObjective
            or AttentionKind.Suggestion => OverviewKind.ToApprove,
        AttentionKind.RuleMet or AttentionKind.NoImprovement or AttentionKind.CheckDue => OverviewKind.Mastery,
        AttentionKind.ReportToPublish => OverviewKind.Reports,
        AttentionKind.SessionChange or AttentionKind.NeedsRescheduling or AttentionKind.ToReassign or AttentionKind.NoSession or AttentionKind.SessionLeftOpen =>
            OverviewKind.Sessions,
        AttentionKind.OverdueConversation => OverviewKind.Conversations,
        AttentionKind.IepEnding or AttentionKind.ReDiagnosisDue or AttentionKind.ReviewDate => OverviewKind.Dates,
        _ => throw new ArgumentOutOfRangeException(nameof(attentionKind), attentionKind, "This reason belongs to no kind of the overview."),
    };

    /// <summary>How many students have a reason of each kind, without the kinds that nobody has.</summary>
    public static IEnumerable<OverviewKindCount> KindsOf(AttentionList list) =>
        list.WaitsForDecision.Concat(list.WorthALook).GroupBy(i => KindOf(i.Kind)).OrderBy(g => g.Key)
            .Select(g => new OverviewKindCount(g.Key.ToString(), StudentsIn(g)));

    /// <summary>A student counts among the decisions when any waits, whatever else there is.</summary>
    public static (int Decisions, int Looks) CountsOf(AttentionList list)
    {
        int decisions = StudentsIn(list.WaitsForDecision);
        return (decisions, StudentsIn(list.WaitsForDecision.Concat(list.WorthALook)) - decisions);
    }

    /// <summary>A student shows the decision that waits longest, and what is worth a look only without one. With a kind only its reasons count, by the same
    /// rule.</summary>
    /// <param name="list">Of one branch, in its order: the one that waits longest first.</param>
    /// <param name="today">In the branch.</param>
    public static (IReadOnlyList<OverviewRow> Decisions, IReadOnlyList<OverviewRow> Looks) Of(
        AttentionList list, OverviewKind? kind, DateOnly today, bool canDecide)
    {
        OverviewRow[] decisions = [.. RowsOf(list.WaitsForDecision)];
        var decided = decisions.Select(r => r.Student.Id).ToHashSet();
        return (decisions, [.. RowsOf(list.WorthALook).Where(r => !decided.Contains(r.Student.Id))]);

        IEnumerable<OverviewRow> RowsOf(IEnumerable<AttentionItem> items) => items.Where(i => kind is null || KindOf(i.Kind) == kind)
            .DistinctBy(i => i.Student.Id).Select(i => new OverviewRow(i.Student, ReasonOf(i, today, canDecide)));
    }

    /// <summary>A report that waits is a Draft, which who only reads does not open. So they get no ids at all: they have no buttons.</summary>
    public static OverviewReason ReasonOf(AttentionItem item, DateOnly today, bool canDecide) => new(
        item.Kind, DaysSince(item.Since, today), canDecide ? item.SubjectId : null, canDecide ? item.IepId : null, item.Objective);

    public static int DaysSince(DateOnly since, DateOnly today) => today.DayNumber - since.DayNumber;

    private static int StudentsIn(IEnumerable<AttentionItem> items) => items.Select(i => i.Student.Id).Distinct().Count();
}
