using Catalog.Domain;
using Catalog.Domain.OwnText;
using SharedKernel;

namespace Catalog.UnitTests;

public sealed class OwnTextObjectiveTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ADecision_IsKept_WithWhoMadeItAndWhen()
    {
        OwnTextObjective text = New();
        (Guid objective, Guid layla) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        Result decided = text.Decide(OwnTextDecision.EditAndAdd, objective, Now, layla);

        Assert.True(decided.IsSuccess);
        Assert.Equal((OwnTextDecision.EditAndAdd, objective, Now, layla), (text.Decision, text.ObjectiveId, text.DecidedAt, text.DecidedBy));
        Assert.Equal("Tells a story", text.PerformanceEn);
    }

    [Theory]
    [InlineData((int)OwnTextDecision.AddAsIs)]
    [InlineData((int)OwnTextDecision.KeepOnIepOnly)]
    public void ASecondDecision_IsRefused_AndTheFirstStays(int second)
    {
        OwnTextObjective text = New();
        var layla = Guid.CreateVersion7();
        text.Decide(OwnTextDecision.KeepOnIepOnly, null, Now, layla);

        Result refused = text.Decide((OwnTextDecision)second, Guid.CreateVersion7(), Now.AddDays(1), Guid.CreateVersion7());

        Assert.Equal(CatalogErrors.OwnTextAlreadyDecided, refused.Error);
        Assert.Equal((OwnTextDecision.KeepOnIepOnly, null, Now, layla), (text.Decision, text.ObjectiveId, text.DecidedAt, text.DecidedBy));
    }

    private static OwnTextObjective New() => OwnTextObjective.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(),
        ("يروي قصة", "Tells a story"), ("أمام زملائه", null), (null, "In 3 of 4 tries"), Now);
}
