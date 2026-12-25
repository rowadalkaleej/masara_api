using Catalog.Application.Features.Checklists;
using Catalog.Application.Features.Definitions;

namespace Catalog.UnitTests;

public sealed class GeneratedCodeTests
{
    private static readonly Guid Checklist = new("0198c0de-0000-7000-8000-000000000001");
    private static readonly Guid Item = new("0198c0de-0000-7000-8000-000000000002");

    [Fact]
    public void ACode_IsItsPrefix_AndTenCharactersWithoutLookAlikes()
    {
        string[] codes = [.. Enumerable.Range(0, 500).Select(_ => GeneratedCode.New(GeneratedCode.OwnText)),
            .. Enumerable.Range(0, 500).Select(_ => GeneratedCode.For(GeneratedCode.OwnText, Guid.NewGuid(), Guid.NewGuid()))];

        Assert.All(codes, c => Assert.Matches("^OWN-[A-HJKMNP-Z2-9]{10}$", c));
        Assert.Equal(codes.Length, codes.Distinct().Count());
    }

    /// <summary>The text is fixed here: another one would no longer find the objectives there are.</summary>
    [Fact]
    public void TheCodeOfTheSameIds_IsTheSameEachTime_AndDependsOnTheirOrder()
    {
        string code = GeneratedCode.For(GeneratedCode.Checklist, Checklist, Item);

        Assert.Equal("CL-CY45ZWGJRD", code);
        Assert.NotEqual(code, GeneratedCode.For(GeneratedCode.Checklist, Item, Checklist));
    }

    [Fact]
    public void TheStampOfAChecklist_IsAnotherOne_WhicheverRowChanges_AndTheSameInAnyOrder()
    {
        (Guid, uint)[] entries = [(Checklist, 10), (Item, 20)];
        uint stamp = ChecklistStamp.Of(5, 6, entries);

        Assert.Equal(stamp, ChecklistStamp.Of(5, 6, [entries[1], entries[0], entries[1]]));

        // Each of these leaves the highest version as it was.
        uint[] others =
        [
            ChecklistStamp.Of(4, 6, entries), ChecklistStamp.Of(5, 7, entries), ChecklistStamp.Of(5, 6, [(Checklist, 11), (Item, 20)]),
            ChecklistStamp.Of(5, 6, [(Checklist, 20), (Item, 10)]), ChecklistStamp.Of(5, 6, [(Item, 20)]),
        ];
        Assert.DoesNotContain(stamp, others);
        Assert.Equal(others.Length, others.Distinct().Count());
    }
}
