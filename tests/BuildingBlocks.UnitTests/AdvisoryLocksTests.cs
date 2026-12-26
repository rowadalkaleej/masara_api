using BuildingBlocks.Persistence;

namespace BuildingBlocks.UnitTests;

/// <summary>The keys of the transaction locks: the same in every instance of the API, and one per purpose and ids.</summary>
public sealed class AdvisoryLocksTests
{
    private const string Purpose = "education.days_off";

    private static readonly Guid First = Guid.Parse("0197a000-0000-7000-8000-000000000001");
    private static readonly Guid Second = Guid.Parse("0197a000-0000-7000-8000-000000000002");

    /// <summary>The numbers were calculated outside .NET. During a deployment, two versions of the API run beside each other and
    /// have to take the same lock.</summary>
    [Fact]
    public void AKey_IsTheSameInEveryProcess()
    {
        Assert.Equal(1699279400149310717L, AdvisoryLocks.Key(Purpose, First));
        Assert.Equal(-182945585978789729L, AdvisoryLocks.Key(Purpose, First, Second));
    }

    [Fact]
    public void AKey_DiffersByPurpose_AndByEachId_AndByTheirOrder()
    {
        long[] keys =
        [
            AdvisoryLocks.Key(Purpose, First),
            AdvisoryLocks.Key(Purpose, Second),
            AdvisoryLocks.Key(Purpose, First, First),
            AdvisoryLocks.Key(Purpose, First, Second),
            AdvisoryLocks.Key(Purpose, Second, First),
            AdvisoryLocks.Key("education.academic_year", First),
            AdvisoryLocks.Key("education.academic_year", First, Second),
        ];

        Assert.Equal(keys.Length, keys.Distinct().Count());
    }
}
