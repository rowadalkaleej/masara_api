using Iep.Domain.Schedules;
using Iep.Domain.Sessions;

namespace Iep.UnitTests;

/// <summary>The order of a teacher's day. Sessions are written as their letter with their number: "A1".</summary>
public sealed class DayListTests
{
    private readonly Dictionary<char, Guid> ids = "ABCDEFGH".ToDictionary(c => c, _ => Guid.CreateVersion7());

    [Fact]
    public void ThePriorities_AreGroups_AndWithinOneTheNumberCounts()
    {
        DayEntry[] day =
        [
            Of('A', SessionPriority.Low, 1), Of('B', SessionPriority.Normal, 4), Of('C', SessionPriority.High, 9), Of('D', SessionPriority.Normal, 2),
            Of('E', SessionPriority.Normal, null),
        ];

        Assert.Equal("CDBEA", Letters(DayList.InOrder(day)));
    }

    [Fact]
    public void ANewOne_GoesAfterAllOthers()
    {
        Assert.Equal(1, DayList.NextOrder([]));
        Assert.Equal(1, DayList.NextOrder([Of('A', SessionPriority.Normal, null)]));
        Assert.Equal(8, DayList.NextOrder([Of('A', SessionPriority.High, 7), Of('B', SessionPriority.Low, 3)]));
    }

    [Theory]
    [InlineData("ABCD", "ABCD")]
    [InlineData("DCBA", "DCBA")]
    [InlineData("BADC", "BADC")]
    public void AnOrder_IsTakenOver(string asked, string expected) =>
        Assert.Equal(expected, After([.. "ABCD".Select((c, i) => Of(c, SessionPriority.Normal, 2 * i + 1))], asked));

    [Fact]
    public void OnlyWhatMoved_GetsAnotherNumber()
    {
        DayEntry[] day = [.. "ABCD".Select((c, i) => Of(c, SessionPriority.Normal, i + 1))];

        Assert.Empty(DayList.Reorder(day, Ids("ABCD")));
        Assert.Equal([(ids['C'], 4), (ids['D'], 3)], DayList.Reorder(day, Ids("ABDC")).Select(c => (c.Key, c.Value)).OrderByDescending(c => c.Value));
    }

    [Fact]
    public void AnOrder_NeverTakesASessionOutOfItsPriority()
    {
        DayEntry[] day =
        [
            Of('A', SessionPriority.High, 1), Of('B', SessionPriority.High, 2), Of('C', SessionPriority.Normal, 3), Of('D', SessionPriority.Normal, 4),
        ];

        Assert.Equal("BADC", After(day, "DBCA"));
    }

    [Fact]
    public void ALockedOne_StaysWhereItIs_AndTheOthersGoAroundIt()
    {
        DayEntry[] day =
        [
            Of('A', SessionPriority.Normal, 1), Of('B', SessionPriority.Normal, 2, isLocked: true), Of('C', SessionPriority.Normal, 3),
            Of('D', SessionPriority.Normal, 4),
        ];

        Assert.Equal("DBCA", After(day, "BDCA"));
        Assert.DoesNotContain(ids['B'], DayList.Reorder(day, Ids("BDCA")).Keys);
    }

    [Fact]
    public void TwoWithTheSameNumber_AndOneWithoutAny_AreOrderedToo()
    {
        DayEntry[] day = [Of('A', SessionPriority.Normal, 1), Of('B', SessionPriority.Normal, 1), Of('C', SessionPriority.Normal, null)];

        Assert.Equal("CBA", After(day, "CBA"));
        Assert.Equal("BCA", After(day, "BCA"));
    }

    private DayEntry Of(char letter, SessionPriority priority, int? order, bool isLocked = false) => new(ids[letter], priority, order, isLocked);

    private Guid[] Ids(string letters) => [.. letters.Select(c => ids[c])];

    private string Letters(IEnumerable<DayEntry> entries) => string.Concat(entries.Select(e => ids.Single(i => i.Value == e.SessionId).Key));

    private string After(DayEntry[] day, string asked)
    {
        IReadOnlyDictionary<Guid, int> changed = DayList.Reorder(day, Ids(asked));
        return Letters(DayList.InOrder(day.Select(e => changed.TryGetValue(e.SessionId, out int order) ? e with { Order = order } : e)));
    }
}
