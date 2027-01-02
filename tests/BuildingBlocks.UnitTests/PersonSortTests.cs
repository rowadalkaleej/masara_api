using BuildingBlocks.Pagination;

namespace BuildingBlocks.UnitTests;

public sealed class PersonSortTests
{
    [Theory]
    [InlineData(null, "Zed", "أ")]
    [InlineData("name", "Zed", "أ")]
    [InlineData("-nameEn", "Zed", "أ")]
    [InlineData("nameEn", "Zed", "Zed")]
    [InlineData(" NAMEEN ", "Zed", "Zed")]
    [InlineData("nameEn", null, "أ")]
    [InlineData("nameEn", "", "أ")]
    public void ThePageAndTheDatabase_SortByTheSameName(string? sort, string? nameEn, string expected)
    {
        Assert.Equal(expected, PersonSort.Key(sort, "أ", nameEn));
        Assert.Equal(expected, PersonSort.Column<Person>(sort, p => p.Name, p => p.NameEn).Compile()(new Person("أ", nameEn)));
    }

    private sealed record Person(string Name, string? NameEn);
}
