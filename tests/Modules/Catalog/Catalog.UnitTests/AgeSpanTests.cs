using System.Text.Json.Nodes;
using Catalog.Application.Features.Definitions;

namespace Catalog.UnitTests;

public sealed class AgeSpanTests
{
    [Theory]
    [InlineData(35, false)]
    [InlineData(36, true)]
    [InlineData(71, true)]
    [InlineData(72, false)]
    public void ASpan_HoldsItsStart_AndNotItsEnd(int age, bool holds) => Assert.Equal(holds, new AgeSpan(36, 72).Holds(age));

    [Theory]
    [InlineData(0, 36, false)]
    [InlineData(72, 100, false)]
    [InlineData(0, 37, true)]
    [InlineData(71, 100, true)]
    [InlineData(40, 50, true)]
    [InlineData(0, 100, true)]
    [InlineData(36, 72, true)]
    public void TwoSpans_Overlap_WhenTheyShareAMonth_AndNotWhenTheyOnlyTouch(int start, int end, bool overlap)
    {
        AgeSpan span = new(36, 72);
        AgeSpan other = new(start, end);

        Assert.Equal((overlap, overlap), (span.Overlaps(other), other.Overlaps(span)));
    }

    [Fact]
    public void ASpan_IsReadFromTheAttributesOfAnAgeRange() =>
        Assert.Equal(new AgeSpan(36, 72), AgeSpan.Of(JsonNode.Parse("""{"startMonths": 36, "endMonths": 72}""")!.AsObject()));
}
