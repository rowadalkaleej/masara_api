using System.Globalization;
using Diagnosis.Domain.Sections;

namespace Diagnosis.UnitTests;

public sealed class StudentAgeTests
{
    [Theory]
    [InlineData("2016-03-10", "2016-03-10", 0)]
    [InlineData("2016-03-10", "2016-04-09", 0)]
    [InlineData("2016-03-10", "2016-04-10", 1)]
    [InlineData("2016-03-10", "2019-06-09", 38)]
    [InlineData("2016-03-10", "2019-06-10", 39)]
    [InlineData("2016-11-20", "2017-02-19", 2)]
    [InlineData("2016-11-20", "2017-02-20", 3)]
    public void TheAge_IsInWholeMonths(string born, string on, int months) => Assert.Equal(months, StudentAge.InMonths(Date(born), Date(on)));

    [Theory]
    [InlineData("2020-01-31", "2020-02-29", 0)]
    [InlineData("2020-01-31", "2020-03-01", 1)]
    [InlineData("2020-02-29", "2021-02-28", 11)]
    [InlineData("2020-02-29", "2021-03-01", 12)]
    public void ADayTheMonthDoesNotHave_ComesOnTheFirstOfTheNext(string born, string on, int months) =>
        Assert.Equal(months, StudentAge.InMonths(Date(born), Date(on)));

    private static DateOnly Date(string date) => DateOnly.Parse(date, CultureInfo.InvariantCulture);
}
