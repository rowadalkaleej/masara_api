using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;

namespace Diagnosis.UnitTests;

/// <summary>The sections of a re-diagnosis are copies of those of the diagnosis before it.</summary>
public sealed class SectionCopyTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Huda = Guid.NewGuid();
    private static readonly Guid Next = Guid.NewGuid();
    private static readonly PickedEntry Talking = new(Guid.NewGuid(), "TALK", "الكلام", "Talking");
    private readonly PickedSkillItem eye = Item("Eye");
    private readonly PickedSkillItem points = Item("Points");
    private readonly PickedSkillItem waves = Item("Waves");
    private readonly Guid first = Guid.NewGuid();
    private readonly Guid second = Guid.NewGuid();

    [Fact]
    public void AnItemThatWasOnTheSectionByItself_Stays_WhenTheNewVersionNoLongerHasIt_WithoutAPlace()
    {
        DiagnosisSection section = Section(eye);
        section.Put([waves], Huda, Now);
        section.Put(List(first, 1, eye, waves, points), Huda, Now);

        DiagnosisSection copy = section.CopyTo(Next, Renewed(List(first, 2)), Huda, Now);

        Assert.Equal(["Eye", "Waves"], NamesOf(copy));
        Assert.All(copy.CurrentItems, i => Assert.Empty(i.Places));
        Assert.Equal(2, Assert.Single(copy.Checklists).VersionNumber);

        // The next re-diagnosis still knows it.
        copy.Put(List(second, 1, eye), Huda, Now);
        Assert.Equal(["Waves", "Eye"], NamesOf(copy.CopyTo(Next, Renewed(List(second, 2)), Huda, Now)));
    }

    [Fact]
    public void AnItemThatWasOnTheSectionByItself_AsksWhatTheNewVersionAsks_UnlessAChecklistKeepsItsOwn()
    {
        PickedSkillItem renewed = eye with { NameEn = "Eye, longer", AgeFromMonths = 24, AgeToMonths = 48 };
        DiagnosisSection section = Section(eye);
        section.Put(List(first, 1, eye), Huda, Now);

        SectionSkillItem item = Assert.Single(section.CopyTo(Next, Renewed(List(first, 2, renewed)), Huda, Now).CurrentItems);
        Assert.Equal((renewed, true), (item.ToPicked(), item.IsByItself));
        Assert.Equal(first, Assert.Single(item.Places).ChecklistId);

        section.Put(List(second, 1, eye), Huda, Now);
        Assert.Equal(eye, Assert.Single(section.CopyTo(Next, Renewed(List(first, 2, renewed)), Huda, Now).CurrentItems).ToPicked());
    }

    [Fact]
    public void AnItemThatOnlyAChecklistBrought_Goes_WhenTheNewVersionNoLongerHasIt()
    {
        DiagnosisSection section = Section(eye);
        section.Put(List(first, 1, points), Huda, Now);

        // Taken off and put back, it is still one of the checklist.
        section.CurrentItems.Single(i => i.NameEn == "Points").Remove(Huda, Now);
        section.Put([points], Huda, Now);

        Assert.Equal(["Eye"], NamesOf(section.CopyTo(Next, Renewed(List(first, 2)), Huda, Now)));
        Assert.Equal(["Eye", "Points"], NamesOf(section.CopyTo(Next, Renewed(), Huda, Now)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnItemOfTwoChecklists_StaysOnTheOneThatKeepsItsVersion(bool isFirstRenewed)
    {
        DiagnosisSection section = Section();
        section.Put(List(first, 1, points, waves), Huda, Now);
        section.Put(List(second, 1, points, waves), Huda, Now.AddMinutes(1));
        (Guid renewed, Guid kept) = isFirstRenewed ? (first, second) : (second, first);

        DiagnosisSection copy = section.CopyTo(Next, Renewed(List(renewed, 2, waves)), Huda, Now);

        Assert.Equal([kept], PlacesOf(copy, "Points"));
        Assert.Equal(new[] { kept, renewed }.Order(), PlacesOf(copy, "Waves").Order());
        Assert.Equal([(first, isFirstRenewed ? 2 : 1), (second, isFirstRenewed ? 1 : 2)],
            copy.Checklists.OrderBy(c => c.AddedAt).Select(c => (c.ChecklistId, c.VersionNumber)));
    }

    [Fact]
    public void ACopy_HasNothingFilledInAndNoRemovedItem_AndTheOldSectionStays()
    {
        DiagnosisSection section = Section(eye, points);
        SectionSkillItem answered = section.CurrentItems.First();
        Assert.True(answered.Answer(null, null, YesNoAnswer.No, "ملاحظة", true).IsSuccess);
        section.CurrentItems.Last().Remove(Huda, Now);

        SectionSkillItem copied = Assert.Single(section.CopyTo(Next, Renewed(), Huda, Now).Items);

        Assert.Equal((eye.Id, null, null, false), (copied.SkillItemId, copied.YesNo, copied.Note, copied.IsNoteInternal));
        Assert.NotEqual(answered.Id, copied.Id);
        Assert.Equal((YesNoAnswer.No, "ملاحظة"), (answered.YesNo, answered.Note));
    }

    private static DiagnosisSection Section(params PickedSkillItem[] items) =>
        DiagnosisSection.Pick(Guid.NewGuid(), new PickedEntry(Guid.NewGuid(), "SPEECH", "النطق", "Speech"), items, Huda, Now);

    private static PickedSkillItem Item(string name) => new(Guid.NewGuid(), $"بند {name}", name, SkillItemType.YesNo, null, Talking, null, null);

    private static PickedChecklist List(Guid id, int version, params PickedSkillItem[] items) =>
        new(id, "قائمة", "Checklist", version, [.. items.Select(i => new PickedChecklistItem("قسم", "Section", i))]);

    private static Dictionary<Guid, PickedChecklist> Renewed(params PickedChecklist[] checklists) => checklists.ToDictionary(c => c.Id);

    private static string[] NamesOf(DiagnosisSection section) => [.. section.CurrentItems.Select(i => i.NameEn)];

    private static Guid[] PlacesOf(DiagnosisSection section, string name) =>
        [.. section.CurrentItems.Single(i => i.NameEn == name).Places.Select(p => p.ChecklistId)];
}
