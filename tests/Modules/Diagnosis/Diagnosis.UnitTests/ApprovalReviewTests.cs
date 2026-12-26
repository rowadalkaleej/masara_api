using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using SharedKernel;

namespace Diagnosis.UnitTests;

/// <summary>What a Supervisor goes through before they approve. The line is 7 and the student is 60 months old.</summary>
public sealed class ApprovalReviewTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Huda = Guid.NewGuid();
    private static readonly PickedEntry Talking = new(Guid.NewGuid(), "TALK", "الكلام", "Talking");

    [Fact]
    public void ItHoldsTheProposedItemsByPriority_AndThenTheWeakPointsWithoutOne()
    {
        DiagnosisSection section = Signed([("Weak", 3), ("Late", 6), ("Strong", 9), ("Second", 2), ("Left out", 9), ("Empty", null)],
            ("Strong", null), ("Weak", 2), ("Second", 1));

        Assert.Equal([("Second", true, false), ("Weak", true, false), ("Strong", false, true), ("Late", true, false)],
            Review(section).ItemsOf(section).Select(r => (r.Item.NameEn, r.IsWeakPoint, r.IsStrength)));
    }

    [Fact]
    public void AnItemAboveTheAge_IsNeitherAWeakPointNorAStrength()
    {
        DiagnosisSection section = Signed([("Weak", 3), ("Strong", 9)], ("Weak", 1), ("Strong", 2));

        Assert.Equal([("Weak", false, false), ("Strong", false, false)],
            Review(section, age: 11).ItemsOf(section).Select(r => (r.Item.NameEn, r.IsWeakPoint, r.IsStrength)));
        Assert.All(["Weak", "Strong"], added => Assert.Equal(DiagnosisErrors.DecisionNotAllowed,
            Confirm(section, 11, ("Weak", added == "Weak" ? DecisionKind.AddToIep : DecisionKind.NoAction, 1), ("Strong", added == "Strong" ? DecisionKind.AddToIep : DecisionKind.NoAction, 1)).Error));
        Assert.True(Confirm(section, 11, ("Weak", DecisionKind.NoAction, null), ("Strong", DecisionKind.NoAction, null)).IsSuccess);
    }

    [Fact]
    public void AWeakPoint_NeedsAPriority_UnlessNothingIsDoneAboutIt()
    {
        DiagnosisSection section = Signed([("Weak", 3)], ("Weak", 1));

        Assert.Equal(DiagnosisErrors.DecisionPriorityRequired, Confirm(section, 60, ("Weak", DecisionKind.AddToIep, null)).Error);
        Assert.Equal(DiagnosisErrors.DecisionPriorityRequired, Confirm(section, 60, ("Weak", DecisionKind.Monitor, null)).Error);
        Assert.Null(section.Items[0].Decision);

        Assert.True(Confirm(section, 60, ("Weak", DecisionKind.NoAction, null)).IsSuccess);
        Assert.Equal((DecisionKind.NoAction, null, Huda), (section.Items[0].Decision!.Decision, section.Items[0].Decision!.Priority, section.Items[0].Decision!.ConfirmedBy));
    }

    [Fact]
    public void AStrength_IsNotMonitored_AndNeedsNoPriority()
    {
        DiagnosisSection section = Signed([("Strong", 9)], ("Strong", 1));

        Assert.Equal(DiagnosisErrors.DecisionNotAllowed, Confirm(section, 60, ("Strong", DecisionKind.Monitor, 1)).Error);
        Assert.True(Confirm(section, 60, ("Strong", DecisionKind.AddToIep, null)).IsSuccess);
    }

    [Fact]
    public void EachItemOfTheReview_HasOneDecision_AndNoOtherItemHas()
    {
        DiagnosisSection section = Signed([("Weak", 3), ("Second", 2), ("Left out", 9)], ("Weak", 1), ("Second", 2));
        (string, DecisionKind, int?) weak = ("Weak", DecisionKind.AddToIep, 1);
        (string, DecisionKind, int?) second = ("Second", DecisionKind.Monitor, 2);

        foreach ((string, DecisionKind, int?)[] decisions in new (string, DecisionKind, int?)[][]
        {
            [], [weak], [weak, weak], [weak, second, weak], [weak, second, ("Left out", DecisionKind.NoAction, null)],
        })
        {
            Assert.Equal(DiagnosisErrors.DecisionsIncomplete, Confirm(section, 60, decisions).Error);
        }

        Assert.All(section.Items, i => Assert.Null(i.Decision));
        Assert.True(Confirm(section, 60, weak, second).IsSuccess);
    }

    /// <summary>Rating items for children of 12 months and more, signed with a proposal for the IEP for the named ones.</summary>
    private static DiagnosisSection Signed((string Name, int? Rating)[] items, params (string Name, int? Priority)[] proposed)
    {
        var section = DiagnosisSection.Pick(Guid.NewGuid(), Talking,
            items.Select(i => new PickedSkillItem(Guid.NewGuid(), i.Name, i.Name, SkillItemType.Rating, null, Talking, 12, null)), Huda, Now);
        foreach ((SectionSkillItem item, (string _, int? rating)) in section.CurrentItems.Zip(items))
        {
            Assert.True(item.Answer(rating, null, null, null, false).IsSuccess);
        }

        Assert.True(section.Sign([.. proposed.Select(p => new DecidedItem(IdOf(section, p.Name), DecisionKind.AddToIep, p.Priority, null, false))], [], Huda, Now).IsSuccess);
        return section;
    }

    private static ApprovalReview Review(DiagnosisSection section, int age = 60) => ApprovalReview.Of([section], 7, age);

    private static Result Confirm(DiagnosisSection section, int age, params (string Name, DecisionKind Decision, int? Priority)[] decisions) =>
        Review(section, age).Confirm([.. decisions.Select(d => new DecidedItem(IdOf(section, d.Name), d.Decision, d.Priority, null, false))], Huda, Now);

    private static Guid IdOf(DiagnosisSection section, string name) => section.Items.Single(i => i.NameEn == name).Id;
}
