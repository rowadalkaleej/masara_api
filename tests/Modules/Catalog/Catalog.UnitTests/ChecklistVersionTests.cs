using Catalog.Domain.Checklists;

namespace Catalog.UnitTests;

public sealed class ChecklistVersionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnOpenVersion_TakesAnotherListOfItems()
    {
        ChecklistVersion version = New();

        version.SetItems("[1]");

        Assert.Equal(("[1]", null, null), (version.Items, version.Content, version.UsedAt));
    }

    [Fact]
    public void AFrozenVersion_KeepsItsFirstCopy_AndRefusesOtherItems()
    {
        ChecklistVersion version = New();

        version.Freeze("first");
        version.Freeze("second");

        Assert.Equal("first", version.Content);
        Assert.Null(version.UsedAt);
        Assert.Throws<InvalidOperationException>(() => version.SetItems("[1]"));
        Assert.Equal("[]", version.Items);
    }

    [Fact]
    public void AUsedVersion_IsFrozen_AndKeepsTheTimeOfTheFirstDiagnosis()
    {
        ChecklistVersion version = New();

        version.Use("first", Now);
        version.Use("second", Now.AddDays(1));

        Assert.Equal(("first", Now), (version.Content, version.UsedAt!.Value));
        Assert.Throws<InvalidOperationException>(() => version.SetItems("[1]"));
    }

    [Fact]
    public void AVersionFrozenByALoad_IsStillMarkedAsUsed_WithTheCopyItHas()
    {
        ChecklistVersion version = New();

        version.Freeze("first");
        version.Use("second", Now);

        Assert.Equal(("first", Now), (version.Content, version.UsedAt!.Value));
    }

    private static ChecklistVersion New() => ChecklistVersion.Create(Guid.CreateVersion7(), 1, "[]", Now, null);
}
