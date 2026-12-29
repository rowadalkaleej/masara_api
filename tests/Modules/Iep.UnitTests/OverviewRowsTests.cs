using Iep.Application.Features.Attention;
using Iep.Contracts.Ieps;

namespace Iep.UnitTests;

/// <summary>What the branch overview makes of an attention list. It is the 20th in the branch, and a student is written as a letter.</summary>
public sealed class OverviewRowsTests
{
    private static readonly DateOnly Today = new(2030, 1, 20);

    private readonly Dictionary<char, IepStudent> students =
        "ABCD".ToDictionary(c => c, c => new IepStudent(Guid.CreateVersion7(), $"{c}1", c.ToString(), null));

    [Fact]
    public void AStudentHasOneRow_WithTheDecisionThatWaitedLongest_AlsoWhenSomethingWorthALookWaitedLonger()
    {
        AttentionList list = new(
            [Item('B', "Referral", 11), Item('A', "RuleMet", 13), Item('A', "SessionChange", 18)],
            [Item('C', "NoSession", 2), Item('A', "CheckDue", 3), Item('C', "ReviewDate", 5), Item('D', "IepEnding", 20)]);

        AssertRows(list, null, ["B Referral 9", "A RuleMet 7"], ["C NoSession 18", "D IepEnding 0"]);
        Assert.Equal((2, 2), OverviewRows.CountsOf(list));
    }

    [Fact]
    public void AKind_CountsStudents_AndHasAsManyRowsAsItSays()
    {
        AttentionList list = new(
            [
                Item('B', "Referral", 11), Item('A', "RuleMet", 13), Item('A', "RuleMet", 14), Item('A', "SessionChange", 18),
                Item('B', "OverdueConversation", 19),
            ],
            [Item('A', "NoSession", 2), Item('A', "CheckDue", 3), Item('C', "SessionLeftOpen", 4), Item('B', "NoImprovement", 12)]);

        OverviewKindCount[] kinds = [.. OverviewRows.KindsOf(list)];

        // In the order that was decided, without those that nobody has.
        Assert.Equal(["ToApprove 1", "Mastery 2", "Sessions 2", "Conversations 1"], kinds.Select(k => $"{k.Kind} {k.Students}"));
        Assert.All(kinds, k =>
        {
            (IReadOnlyList<OverviewRow> decisions, IReadOnlyList<OverviewRow> looks) = OverviewRows.Of(list, Enum.Parse<OverviewKind>(k.Kind), Today, canDecide: true);
            Assert.Equal(k.Students, decisions.Count + looks.Count);
        });
    }

    [Fact]
    public void WithAKind_ADecisionOfThatKindComesBeforeWhatIsWorthALook_AlsoWhenThatWaitedLonger()
    {
        AttentionList list = new(
            [Item('B', "Referral", 1), Item('A', "SessionChange", 17), Item('B', "NeedsRescheduling", 18), Item('A', "ToReassign", 19)],
            [Item('A', "NoSession", 2), Item('C', "NoSession", 3), Item('C', "SessionLeftOpen", 4)]);

        AssertRows(list, OverviewKind.Sessions, ["A SessionChange 3", "B NeedsRescheduling 2"], ["C NoSession 17"]);
    }

    [Theory]
    [InlineData(nameof(OverviewKind.ToApprove), "Referral GuardianUpload DiagnosisToApprove DraftIep PendingObjective Suggestion")]
    [InlineData(nameof(OverviewKind.Mastery), "RuleMet NoImprovement CheckDue")]
    [InlineData(nameof(OverviewKind.Reports), "ReportToPublish")]
    [InlineData(nameof(OverviewKind.Sessions), "SessionChange NeedsRescheduling ToReassign NoSession SessionLeftOpen")]
    [InlineData(nameof(OverviewKind.Conversations), "OverdueConversation")]
    [InlineData(nameof(OverviewKind.Dates), "IepEnding ReDiagnosisDue ReviewDate")]
    public void EachKind_HoldsTheReasonsThatWereDecided(string kind, string reasons) => Assert.Equal(
        reasons.Split(' ').Order(StringComparer.Ordinal),
        Enum.GetNames<AttentionKind>().Where(k => OverviewRows.KindOf(k).ToString() == kind).Order(StringComparer.Ordinal));

    /// <summary>What a button acts on is for whoever may use it.</summary>
    [Fact]
    public void WhoOnlyReads_GetsNoIds()
    {
        AttentionItem item = Item('A', "ReportToPublish", 19) with { IepId = Guid.CreateVersion7() };

        OverviewReason decides = OverviewRows.ReasonOf(item, Today, canDecide: true);

        Assert.Equal((item.SubjectId, item.IepId), (decides.SubjectId, decides.IepId));
        Assert.Equal(new OverviewReason("ReportToPublish", 1, null, null, null), OverviewRows.ReasonOf(item, Today, canDecide: false));
    }

    private AttentionItem Item(char student, string kind, int day) =>
        new(kind, students[student], Guid.Empty, new DateOnly(2030, 1, day), Guid.CreateVersion7(), null, null);

    /// <summary>"B Referral 9": who, why, and for how many days.</summary>
    private static void AssertRows(AttentionList list, OverviewKind? kind, string[] decisions, string[] looks)
    {
        (IReadOnlyList<OverviewRow> actualDecisions, IReadOnlyList<OverviewRow> actualLooks) = OverviewRows.Of(list, kind, Today, canDecide: true);
        Assert.Equal(decisions, actualDecisions.Select(LineOf));
        Assert.Equal(looks, actualLooks.Select(LineOf));

        static string LineOf(OverviewRow row) => $"{row.Student.FullNameAr} {row.Reason.Kind} {row.Reason.WaitingDays}";
    }
}
