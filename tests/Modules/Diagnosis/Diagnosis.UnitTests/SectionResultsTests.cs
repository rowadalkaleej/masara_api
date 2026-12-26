using Diagnosis.Domain.Sections;

namespace Diagnosis.UnitTests;

public sealed class SectionResultsTests
{
    private const int Line = 7;
    private const int Age = 48;

    private static readonly Guid Checklist = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid SelfCare = Guid.Parse("00000000-0000-0000-0000-0000000000a4");
    private static readonly Guid Motor = Guid.Parse("00000000-0000-0000-0000-0000000000a3");
    private static readonly Guid Language = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid Social = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Writing = Guid.Parse("00000000-0000-0000-0000-0000000000a5");

    private static readonly SkillItemAnswer Yes = new SkillItemAnswer.YesNo(YesNoAnswer.Yes);
    private static readonly SkillItemAnswer No = new SkillItemAnswer.YesNo(YesNoAnswer.No);
    private static readonly SkillItemAnswer NotAssessed = new SkillItemAnswer.YesNo(YesNoAnswer.NotAssessed);

    [Theory]
    [InlineData(0, 7, true)]
    [InlineData(6, 7, true)]
    [InlineData(7, 7, false)]
    [InlineData(10, 7, false)]
    [InlineData(4, 5, true)]
    [InlineData(5, 5, false)]
    [InlineData(6, 5, false)]
    [InlineData(0, 0, false)]
    [InlineData(9, 10, true)]
    [InlineData(10, 10, false)]
    public void ARating_IsAWeakPoint_BelowTheLine(int score, int line, bool weak) =>
        Assert.Equal(weak, IsWeakPoint(new SkillItemAnswer.Rating(score), line));

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void ARating_OutsideZeroToTen_IsRefused(int score) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new SkillItemAnswer.Rating(score));

    [Theory]
    [InlineData(59.9, true, true)]
    [InlineData(60, true, false)]
    [InlineData(60.1, true, false)]
    [InlineData(0, true, true)]
    [InlineData(59.9, false, false)]
    [InlineData(60, false, false)]
    [InlineData(60.1, false, true)]
    [InlineData(0, false, false)]
    public void AQuantity_IsAWeakPoint_WhenItMissesItsTargetOf60(double value, bool higherIsBetter, bool weak) =>
        Assert.Equal(weak, IsWeakPoint(new SkillItemAnswer.Quantity(60m, higherIsBetter, (decimal)value)));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AYesOrNoItem_IsAWeakPoint_WhenAnsweredNo(bool yes, bool weak) =>
        Assert.Equal(weak, IsWeakPoint(new SkillItemAnswer.YesNo(yes ? YesNoAnswer.Yes : YesNoAnswer.No)));

    [Fact]
    public void AnItemNotAssessed_IsNeverAWeakPoint() => Assert.False(IsWeakPoint(new SkillItemAnswer.YesNo(YesNoAnswer.NotAssessed)));

    [Fact]
    public void AnUnansweredItem_IsNeverAWeakPoint()
    {
        Assert.False(IsWeakPoint(new SkillItemAnswer.Rating(null)));
        Assert.False(IsWeakPoint(new SkillItemAnswer.Quantity(60m, true, null)));
        Assert.False(IsWeakPoint(new SkillItemAnswer.Quantity(60m, false, null)));
        Assert.False(IsWeakPoint(new SkillItemAnswer.YesNo(null)));
    }

    [Fact]
    public void WeakPoints_ComeInItemOrder()
    {
        SkillItem no = new(Guid.Parse("00000000-0000-0000-0000-000000000003"), new SkillItemAnswer.YesNo(YesNoAnswer.No));
        SkillItem strong = new(Guid.Parse("00000000-0000-0000-0000-000000000004"), new SkillItemAnswer.Rating(10));
        SkillItem rating = new(Guid.Parse("00000000-0000-0000-0000-000000000001"), new SkillItemAnswer.Rating(6));
        SkillItem quantity = new(Guid.Parse("00000000-0000-0000-0000-000000000002"), new SkillItemAnswer.Quantity(3, false, 4));

        Assert.Equal([no.Id, rating.Id, quantity.Id], SectionResults.Calculate([no, strong, rating, quantity], Line, Age).WeakPoints);
    }

    [Fact]
    public void TheStrengths_AreTheOtherAnsweredItems_AtOrBelowTheAge()
    {
        SkillItem[] strong =
        [
            new(Guid.NewGuid(), new SkillItemAnswer.Rating(7)), new(Guid.NewGuid(), new SkillItemAnswer.Quantity(60m, true, 60m)), new(Guid.NewGuid(), Yes, 48, 59),
        ];
        SkillItem[] none =
        [
            new(Guid.NewGuid(), new SkillItemAnswer.Rating(6)), new(Guid.NewGuid(), No), new(Guid.NewGuid(), NotAssessed),
            new(Guid.NewGuid(), new SkillItemAnswer.Rating(null)), new(Guid.NewGuid(), new SkillItemAnswer.Quantity(60m, true, null)), new(Guid.NewGuid(), Yes, 49, 60),
        ];

        Assert.Equal(strong.Select(i => i.Id), SectionResults.Calculate([.. none, .. strong], Line, 48).Strengths);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(47, 59, true)]
    [InlineData(48, 59, true)]
    [InlineData(49, 59, false)]
    [InlineData(12, 24, true)]
    public void AnItemAboveTheStudentsAge_IsNeverAWeakPoint(int? ageFrom, int? ageTo, bool weak)
    {
        SkillItem item = new(Guid.NewGuid(), new SkillItemAnswer.Rating(0), ageFrom, ageTo);

        Assert.Equal(weak ? [item.Id] : [], SectionResults.Calculate([item], Line, 48).WeakPoints);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, 70)]
    [InlineData(10, 100)]
    public void ARating_CountsAsItsScoreTimesTen(int score, int percentage) =>
        AssertPercentage(percentage, new SkillItemAnswer.Rating(score));

    [Theory]
    [InlineData(59, true, 0)]
    [InlineData(60, true, 100)]
    [InlineData(120, true, 100)]
    [InlineData(59, false, 100)]
    [InlineData(60, false, 100)]
    [InlineData(61, false, 0)]
    public void AQuantity_CountsAs100_WhenItMeetsItsTargetOf60_AndAs0Otherwise(int value, bool higherIsBetter, int percentage) =>
        AssertPercentage(percentage, new SkillItemAnswer.Quantity(60m, higherIsBetter, value));

    [Fact]
    public void AYes_CountsAs100_AndANo_As0()
    {
        AssertPercentage(100m, Yes);
        AssertPercentage(0m, No);
    }

    [Fact]
    public void APercentage_IsTheUnroundedAverage()
    {
        AssertPercentage(33.333333333333333333333333333m, Yes, No, No);
        AssertPercentage(67.5m, new SkillItemAnswer.Rating(7), Yes, new SkillItemAnswer.Quantity(5, true, 4), Yes);
    }

    [Fact]
    public void APercentage_LeavesOutItemsNotAssessedAndUnanswered() =>
        AssertPercentage(
            50m,
            Yes,
            NotAssessed,
            new SkillItemAnswer.Rating(null),
            No,
            new SkillItemAnswer.Quantity(5, true, null),
            new SkillItemAnswer.YesNo(null));

    [Theory]
    [InlineData(null, 50)]
    [InlineData(47, 50)]
    [InlineData(48, 50)]
    [InlineData(49, 100)]
    public void APercentage_LeavesOutItemsAboveTheStudentsAge(int? ageFrom, int percentage)
    {
        ChecklistPlace place = new(Checklist, "Dressing", SelfCare);
        SkillItem no = new(Guid.NewGuid(), No, ageFrom, ageFrom + 11, [place]);

        var results = SectionResults.Calculate([new(Guid.NewGuid(), Yes, Checklists: [place]), no], Line, 48);

        Assert.Equal([new(Checklist, "Dressing", percentage)], results.ChecklistSections);
        Assert.Equal([new(SelfCare, percentage)], results.SkillAreas);
    }

    [Fact]
    public void WithNothingToCount_ThePercentageIsNull_NotZero()
    {
        AssertPercentage(null, NotAssessed, new SkillItemAnswer.Rating(null));

        ChecklistPlace place = new(Checklist, "Dressing", SelfCare);
        var aboveAge = SectionResults.Calculate([new(Guid.NewGuid(), Yes, 49, 60, [place])], Line, 48);
        Assert.Equal([new(Checklist, "Dressing", null)], aboveAge.ChecklistSections);
        Assert.Equal([new(SelfCare, null)], aboveAge.SkillAreas);
    }

    [Fact]
    public void ChecklistSections_AndSkillAreas_EachHaveTheirOwnPercentage_InTheOrderTheyFirstAppear()
    {
        var results = SectionResults.Calculate(
            [
                Item(Yes, SelfCare, "Morning"),
                Item(No, Motor, "Morning"),
                Item(new SkillItemAnswer.Rating(8), SelfCare, "Evening"),
                Item(No, SelfCare, "Morning"),
            ],
            Line,
            Age);

        Assert.Equal([new(Checklist, "Morning", 33.333333333333333333333333333m), new(Checklist, "Evening", 80m)], results.ChecklistSections);
        Assert.Equal([new(SelfCare, 60m), new(Motor, 0m)], results.SkillAreas);
    }

    [Fact]
    public void TwoChecklists_KeepTheirSectionsApart_AndShareASkillArea()
    {
        var other = Guid.Parse("00000000-0000-0000-0000-0000000000c2");
        SkillItem second = new(Guid.NewGuid(), No, Checklists: [new(other, "Morning", SelfCare)]);

        var results = SectionResults.Calculate([Item(Yes, SelfCare, "Morning"), second], Line, Age);

        Assert.Equal([new(Checklist, "Morning", 100m), new(other, "Morning", 0m)], results.ChecklistSections);
        Assert.Equal([new(SelfCare, 50m)], results.SkillAreas);
    }

    [Fact]
    public void AnItemOfTwoChecklists_CountsInBoth_AndOnceInItsSkillArea_WithOneDefaultProposal()
    {
        var other = Guid.Parse("00000000-0000-0000-0000-0000000000c2");
        SkillItem ofBoth = new(Guid.NewGuid(), No, Checklists: [new(Checklist, "Morning", SelfCare, 0), new(other, "Washing", SelfCare, 3)]);
        SkillItem ofFirst = new(Guid.NewGuid(), Yes, Checklists: [new(Checklist, "Evening", SelfCare, 1)]);

        // The second checklist moved the item behind the one of the evening. The sections of the first keep their order.
        var results = SectionResults.Calculate([ofFirst, ofBoth], Line, Age);

        Assert.Equal([new(Checklist, "Morning", 0m), new(Checklist, "Evening", 100m), new(other, "Washing", 0m)], results.ChecklistSections);
        Assert.Equal([new(SelfCare, 50m)], results.SkillAreas);
        Assert.Equal([new(ofBoth.Id, ProposedDecision.AddToIep, 1)], results.DefaultProposals);
    }

    [Fact]
    public void ItemsFromNoChecklist_CountInNoPercentage()
    {
        var results = SectionResults.Calculate([new(Guid.NewGuid(), No), Item(Yes, SelfCare)], Line, Age);

        Assert.Equal([new(Checklist, "Section", 100m)], results.ChecklistSections);
        Assert.Equal([new(SelfCare, 100m)], results.SkillAreas);
    }

    [Fact]
    public void WithFourSkillAreas_TheLowestThreeAreAddedToTheIep_AndTheFourthIsMonitored()
    {
        SkillItem selfCare = Item(new SkillItemAnswer.Rating(6), SelfCare);
        SkillItem motor = Item(new SkillItemAnswer.Rating(2), Motor);
        SkillItem language = Item(new SkillItemAnswer.Rating(5), Language);
        SkillItem social = Item(new SkillItemAnswer.Rating(0), Social);

        Assert.Equal(
            [
                new(social.Id, ProposedDecision.AddToIep, 1),
                new(motor.Id, ProposedDecision.AddToIep, 2),
                new(language.Id, ProposedDecision.AddToIep, 3),
                new(selfCare.Id, ProposedDecision.Monitor, 4),
            ],
            DefaultProposals(selfCare, motor, language, social));
    }

    [Fact]
    public void WithThreeSkillAreas_AllAreAddedToTheIep()
    {
        SkillItem selfCare = Item(new SkillItemAnswer.Rating(6), SelfCare);
        SkillItem motor = Item(new SkillItemAnswer.Rating(2), Motor);
        SkillItem language = Item(new SkillItemAnswer.Rating(5), Language);

        Assert.Equal(
            [
                new(motor.Id, ProposedDecision.AddToIep, 1),
                new(language.Id, ProposedDecision.AddToIep, 2),
                new(selfCare.Id, ProposedDecision.AddToIep, 3),
            ],
            DefaultProposals(selfCare, motor, language));
    }

    [Fact]
    public void SkillAreasWithTheSamePercentage_KeepTheOrderTheyFirstAppear_AlsoAtTheThirdPlace()
    {
        SkillItem selfCare = Item(No, SelfCare);
        SkillItem motor = Item(No, Motor);
        SkillItem language = Item(No, Language);
        SkillItem social = Item(No, Social);

        Assert.Equal(
            [
                new(selfCare.Id, ProposedDecision.AddToIep, 1),
                new(motor.Id, ProposedDecision.AddToIep, 2),
                new(language.Id, ProposedDecision.AddToIep, 3),
                new(social.Id, ProposedDecision.Monitor, 4),
            ],
            DefaultProposals(selfCare, motor, language, social));
    }

    [Fact]
    public void WeakPointsOfOneSkillArea_ShareItsPriority_AndComeInItemOrder()
    {
        SkillItem firstSelfCare = Item(No, SelfCare, "Morning");
        SkillItem motor = Item(No, Motor, "Morning");
        SkillItem strength = Item(Yes, SelfCare, "Morning");
        SkillItem secondSelfCare = Item(new SkillItemAnswer.Rating(6), SelfCare, "Evening");

        Assert.Equal(
            [
                new(motor.Id, ProposedDecision.AddToIep, 1),
                new(firstSelfCare.Id, ProposedDecision.AddToIep, 2),
                new(secondSelfCare.Id, ProposedDecision.AddToIep, 2),
            ],
            DefaultProposals(firstSelfCare, motor, strength, secondSelfCare));
    }

    [Fact]
    public void ASkillAreaWithNothingToCount_TakesNoPlaceBeforeTheOthers()
    {
        SkillItem notAssessed = Item(NotAssessed, SelfCare);
        SkillItem aboveAge = new(Guid.NewGuid(), No, 49, 60, [new(Checklist, "Section", Writing)]);
        SkillItem motor = Item(new SkillItemAnswer.Rating(1), Motor);
        SkillItem language = Item(new SkillItemAnswer.Rating(2), Language);
        SkillItem social = Item(new SkillItemAnswer.Rating(3), Social);

        Assert.Equal(
            [
                new(motor.Id, ProposedDecision.AddToIep, 1),
                new(language.Id, ProposedDecision.AddToIep, 2),
                new(social.Id, ProposedDecision.AddToIep, 3),
            ],
            DefaultProposals(notAssessed, aboveAge, motor, language, social));
    }

    [Fact]
    public void ASkillAreaWithoutWeakPoints_KeepsItsPlaceInTheOrder()
    {
        SkillItem language = Item(new SkillItemAnswer.Rating(7), Language);
        SkillItem motorWeak = Item(new SkillItemAnswer.Rating(6), Motor);
        SkillItem motorStrong = Item(new SkillItemAnswer.Rating(10), Motor);

        Assert.Equal([new(motorWeak.Id, ProposedDecision.AddToIep, 2)], DefaultProposals(language, motorWeak, motorStrong));
    }

    [Fact]
    public void AWeakPointFromNoChecklist_GetsNoDefaultProposal()
    {
        SkillItem standard = new(Guid.NewGuid(), No);
        SkillItem fromChecklist = Item(No, SelfCare);

        var results = SectionResults.Calculate([standard, fromChecklist], Line, Age);

        Assert.Equal([standard.Id, fromChecklist.Id], results.WeakPoints);
        Assert.Equal([new(fromChecklist.Id, ProposedDecision.AddToIep, 1)], results.DefaultProposals);
    }

    [Fact]
    public void ASectionWithoutItems_HasNoResults()
    {
        var results = SectionResults.Calculate([], Line, Age);

        Assert.Empty(results.WeakPoints);
        Assert.Empty(results.Strengths);
        Assert.Empty(results.ChecklistSections);
        Assert.Empty(results.SkillAreas);
        Assert.Empty(results.DefaultProposals);
    }

    private static IReadOnlyList<DefaultProposal> DefaultProposals(params SkillItem[] items) =>
        SectionResults.Calculate(items, Line, Age).DefaultProposals;

    private static SkillItem Item(SkillItemAnswer answer, Guid skillArea, string section = "Section") =>
        new(Guid.NewGuid(), answer, Checklists: [new(Checklist, section, skillArea)]);

    private static void AssertPercentage(decimal? expected, params SkillItemAnswer[] answers)
    {
        var results = SectionResults.Calculate([.. answers.Select(a => Item(a, SelfCare))], Line, Age);

        Assert.Equal([new(Checklist, "Section", expected)], results.ChecklistSections);
        Assert.Equal([new(SelfCare, expected)], results.SkillAreas);
    }

    private static bool IsWeakPoint(SkillItemAnswer answer, int line = Line)
    {
        SkillItem item = new(Guid.NewGuid(), answer);
        return SectionResults.Calculate([item], line, Age).WeakPoints.Contains(item.Id);
    }
}
