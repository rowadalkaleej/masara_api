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

    [Theory]
    [InlineData("name", "AZ")]
    [InlineData("-name", "ZA")]
    [InlineData("nameEn", "ZA")]
    [InlineData(" -NAMEEN ", "AZ")]
    [InlineData("-", "AZ")]
    [InlineData("--name", "AZ")]
    [InlineData("- name", "AZ")]
    public void AListThatCanBeTurnedAround_KnowsTheSameNames(string sort, string expected)
    {
        IQueryable<Person> people = new Person[] { new("Z", "a"), new("A", "b") }.AsQueryable();

        Assert.Equal(expected, string.Concat(people.OrderEitherWay(sort, p => p.Name, p => p.NameEn).Select(p => p.Name)));
    }

    [Theory]
    [InlineData("name", true)]
    [InlineData("-NAMEEN", true)]
    [InlineData("createdAt", false)]
    [InlineData(null, false)]
    public void AListWithOtherOrders_AsksWhetherItIsByName(string? sort, bool expected) => Assert.Equal(expected, PersonSort.IsEitherWay(sort));

    [Fact]
    public void InMemory_ASmallLetterStandsWithItsCapital()
    {
        List<string> names = ["بدر", "Zed", "al-Harbi", "أحمد", "Adam"];

        Assert.Equal(["Adam", "al-Harbi", "Zed", "أحمد", "بدر"], names.Order(PersonSort.Names));
    }

    private sealed record Person(string Name, string? NameEn);
}
