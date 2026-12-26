using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using SharedKernel;

namespace Diagnosis.UnitTests;

/// <summary>A signed section no longer changes, until it is returned.</summary>
public sealed class SectionStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Huda = Guid.NewGuid();
    private static readonly PickedEntry Discipline = new(Guid.NewGuid(), "SPEECH", "النطق", "Speech");

    [Fact]
    public void ASignedSection_RefusesEveryChange_AndStaysAsItIs()
    {
        DiagnosisSection section = Section();
        Assert.All(Changes(section), change => Assert.True(change().IsSuccess));
        Assert.True(section.Sign([], [], Huda, Now).IsSuccess);
        (int items, int tools, int checklists) = (section.Items.Count, section.Tools.Count, section.Checklists.Count);

        Assert.All(Changes(section), change => Assert.Equal(DiagnosisErrors.SectionSigned, change().Error));

        Assert.Equal((items, tools, checklists), (section.Items.Count, section.Tools.Count, section.Checklists.Count));
        Assert.Equal((SectionState.Signed, Huda, Now), (section.State, section.SignedBy, section.SignedAt));
    }

    [Fact]
    public void OnlyASignedSection_IsReturned_AndThenItChangesAgain()
    {
        DiagnosisSection section = Section();
        Assert.Equal(DiagnosisErrors.SectionNotSigned, section.Return("سبب", Huda, Now).Error);
        Assert.Equal((SectionState.Open, null), (section.State, section.ReturnReason));

        section.Sign([], [], Huda, Now);
        Assert.True(section.Return(" أكمل الملاحظات. ", Huda, Now).IsSuccess);
        Assert.Equal((SectionState.Returned, "أكمل الملاحظات.", null), (section.State, section.ReturnReason, section.SignedBy));
        Assert.Equal(DiagnosisErrors.SectionNotSigned, section.Return("سبب", Huda, Now).Error);

        Assert.All(Changes(section), change => Assert.True(change().IsSuccess));
        Assert.True(section.Sign([], [], Huda, Now).IsSuccess);
    }

    /// <summary>Every change but the signature, each with something new.</summary>
    private static Func<Result>[] Changes(DiagnosisSection section) =>
    [
        () => section.GiveTo(Huda, Now),
        () => section.Write(new SectionTexts("ملاحظة", null, null, null, false)),
        () => section.Record([new RecordedTool(Discipline, new DateOnly(2026, 9, 1), [])], Huda, Now),
        () => section.Put([Item()], Huda, Now),
        () => section.Put(new PickedChecklist(Guid.NewGuid(), "قائمة", "Checklist", 1, [new PickedChecklistItem("قسم", "Section", Item())]), Huda, Now),
        () => section.ReplaceProposals(Now),
    ];

    private static DiagnosisSection Section() => DiagnosisSection.Pick(Guid.NewGuid(), Discipline, [Item()], Huda, Now);

    private static PickedSkillItem Item() => new(Guid.NewGuid(), "بند", "Item", SkillItemType.YesNo, null, Discipline, null, null);
}
