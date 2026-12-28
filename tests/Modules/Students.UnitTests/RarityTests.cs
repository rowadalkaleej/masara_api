using System.Globalization;
using Students.Domain.Erasure;

namespace Students.UnitTests;

/// <summary>Fewer than 5 students of a school year who share age, city, grade and diagnosis are too rare (masara_docs, ADR 1).</summary>
public class RarityTests
{
    private static readonly Guid Year = Guid.NewGuid(), NextYear = Guid.NewGuid();
    private static readonly Guid Grade1 = Guid.NewGuid(), Grade2 = Guid.NewGuid(), Primary = Guid.NewGuid(), Kindergarten = Guid.NewGuid();
    private static readonly Guid Autism = Guid.NewGuid(), Rett = Guid.NewGuid(), Developmental = Guid.NewGuid(), Sensory = Guid.NewGuid();

    private static StudentTraits Child(int age = 7, string? city = "Riyadh", Guid? grade = null, Guid? diagnosis = null, Guid? year = null, Guid? stage = null, Guid? category = null) =>
        new(year ?? Year, city, age, age, grade ?? Grade1, stage ?? Primary, new HashSet<Guid> { diagnosis ?? Autism }, new HashSet<Guid> { category ?? Developmental });

    private static Broadness Resolve(StudentTraits child, IEnumerable<StudentTraits> others) => Rarity.Resolve([child], [.. others])[0].Broadness;

    [Fact]
    public void FiveAlike_StayAsTheyAre_AndFourDoNot()
    {
        Assert.Equal(Broadness.Exact, Resolve(Child(), Enumerable.Repeat(Child(), 4)));
        Assert.Equal(Broadness.NoAge, Resolve(Child(), Enumerable.Repeat(Child(), 3)));
        Assert.Equal(Broadness.Exact, Resolve(Child(city: "Riyadh"), Enumerable.Repeat(Child(city: " riyadh "), 4)));
    }

    [Fact]
    public void EachStep_IsTakenWhenItIsTheFirstThatIsEnough()
    {
        Assert.Equal(Broadness.NoCity, Resolve(Child(), Enumerable.Repeat(Child(city: "Jeddah"), 4)));
        Assert.Equal(Broadness.AgeRange, Resolve(Child(age: 7), Enumerable.Repeat(Child(age: 8), 4)));
        Assert.Equal(Broadness.CategoryOnly, Resolve(Child(), Enumerable.Repeat(Child(diagnosis: Rett), 4)));
        Assert.Equal(Broadness.StageOnly, Resolve(Child(), Enumerable.Repeat(Child(grade: Grade2), 4)));
        Assert.Equal(Broadness.NoDiagnosisOrGrade, Resolve(Child(), Enumerable.Repeat(Child(category: Sensory), 4)));
        Assert.Equal(Broadness.NoDiagnosisOrGrade, Resolve(Child(), Enumerable.Repeat(Child(stage: Kindergarten, grade: Grade2), 4)));
        Assert.Equal(Broadness.NoAge, Resolve(Child(age: 18), Enumerable.Repeat(Child(age: 7), 4)));
    }

    [Fact]
    public void OneRareYear_MakesEveryYearBroader()
    {
        IReadOnlyList<StudentTraits> left = Rarity.Resolve([Child(), Child(age: 8, year: NextYear)],
            [.. Enumerable.Repeat(Child(), 4), .. Enumerable.Repeat(Child(age: 8, year: NextYear, city: "Jeddah"), 4)]);
        Assert.All(left, y => Assert.Null(y.City));
    }

    [Fact]
    public void WhatIsLeft_IsWhatTheStepSays()
    {
        StudentTraits left = Rarity.Resolve([Child(age: 7)], [])[0];
        Assert.Equal(new StudentTraits(Year, null, null, null, null, null, left.DiagnosisIds, left.CategoryIds, Broadness.NoAge), left);
        Assert.Empty(left.DiagnosisIds);
        Assert.Empty(left.CategoryIds);
    }

    /// <summary>6 to 8 and then 9 to 11 could only be a child of 8 who turned 9.</summary>
    [Fact]
    public void TheRangesOfTwoYears_DoNotGiveTheAgeAway()
    {
        IReadOnlyList<StudentTraits> left = StudentTraits.Broader([Child(age: 9, year: NextYear), Child(age: 8)], Broadness.AgeRange);
        Assert.Equal([(7, 9), (6, 8)], left.Select(y => (y.AgeFrom, y.AgeTo)));
    }

    [Fact]
    public void SomeoneWhoWasMadeBroader_CountsOnlyForAsBroadATrait()
    {
        StudentTraits erased = StudentTraits.Broader([Child(city: "Riyadh")], Broadness.NoCity)[0];
        Assert.Equal(Broadness.NoCity, Resolve(Child(city: "Riyadh"), Enumerable.Repeat(erased, 4)));
    }

    [Theory]
    [InlineData("2016-03-10", "2023-03-09", 6)]
    [InlineData("2016-03-10", "2023-03-10", 7)]
    [InlineData("2016-02-29", "2023-02-28", 7)]
    [InlineData("2016-02-29", "2024-02-28", 7)]
    public void Age_IsInWholeYears(string born, string day, int age) => Assert.Equal(age, Rarity.AgeOn(DateOnly.Parse(born, CultureInfo.InvariantCulture), DateOnly.Parse(day, CultureInfo.InvariantCulture)));
}
