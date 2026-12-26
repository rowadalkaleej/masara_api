using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using SharedKernel;

namespace Diagnosis.UnitTests;

/// <summary>What an educational diagnosis lets happen in each of its states.</summary>
public sealed class EducationalDiagnosisStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Huda = Guid.NewGuid();

    [Fact]
    public void ItIsSubmitted_WhileEverySectionIsSigned()
    {
        EducationalDiagnosis diagnosis = Started();

        Assert.False(diagnosis.FollowSections(allSigned: false, Now).Value);
        Assert.True(diagnosis.FollowSections(allSigned: true, Now).Value);
        Assert.Equal((EducationalDiagnosisState.Submitted, Now), (diagnosis.State, diagnosis.SubmittedAt));

        // Only the first time tells that it became Submitted.
        Assert.False(diagnosis.FollowSections(allSigned: true, Now.AddDays(1)).Value);
        Assert.Equal(Now, diagnosis.SubmittedAt);

        Assert.False(diagnosis.FollowSections(allSigned: false, Now).Value);
        Assert.Equal((EducationalDiagnosisState.InProgress, null), (diagnosis.State, diagnosis.SubmittedAt));
    }

    [Fact]
    public void OnlyASubmittedDiagnosis_IsApproved_AndOnlyOnce()
    {
        EducationalDiagnosis diagnosis = Started();
        Assert.Equal(DiagnosisErrors.DiagnosisNotSubmitted, Approve(diagnosis).Error);
        Assert.Equal((EducationalDiagnosisState.InProgress, null, null), (diagnosis.State, diagnosis.Category, diagnosis.ApprovedAt));

        diagnosis.FollowSections(allSigned: true, Now);
        Assert.True(Approve(diagnosis).IsSuccess);
        Assert.Equal((EducationalDiagnosisState.Approved, "Eligible", Huda, Now, 129),
            (diagnosis.State, diagnosis.Outcome, diagnosis.ApprovedBy, diagnosis.ApprovedAt, diagnosis.ApprovedAgeInMonths));

        Assert.Equal(DiagnosisErrors.DiagnosisNotSubmitted, Approve(diagnosis, EligibilityOutcome.NotEligible).Error);
        Assert.Equal("Eligible", diagnosis.Outcome);
    }

    [Theory]
    [InlineData(nameof(EligibilityOutcome.Eligible), false)]
    [InlineData(nameof(EligibilityOutcome.NotEligible), false)]
    [InlineData(nameof(EligibilityOutcome.UnderObservation), true)]
    public void OnlyUnderObservation_TakesAReviewDate(string outcome, bool takes)
    {
        EducationalDiagnosis diagnosis = Started();
        diagnosis.FollowSections(allSigned: true, Now);

        Result approved = Approve(diagnosis, Enum.Parse<EligibilityOutcome>(outcome), new DateOnly(2027, 1, 1));

        Assert.Equal(takes ? Error.None : DiagnosisErrors.ReviewDateNotAllowed, approved.Error);
        Assert.Equal(takes ? EducationalDiagnosisState.Approved : EducationalDiagnosisState.Submitted, diagnosis.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NothingChanges_InAnApprovedOrCancelledDiagnosis(bool isApproved)
    {
        EducationalDiagnosis diagnosis = Started();
        diagnosis.FollowSections(allSigned: true, Now);
        Assert.True((isApproved ? Approve(diagnosis) : diagnosis.Cancel(null, Huda, Now)).IsSuccess);
        EducationalDiagnosisState final = diagnosis.State;

        Assert.Equal(DiagnosisErrors.DiagnosisNotOpen, diagnosis.FollowSections(allSigned: false, Now).Error);
        Assert.Equal(DiagnosisErrors.DiagnosisNotOpen, diagnosis.FollowSections(allSigned: true, Now).Error);
        Assert.Equal(DiagnosisErrors.DiagnosisNotOpen, diagnosis.Cancel("سبب", Huda, Now).Error);
        Assert.Equal(DiagnosisErrors.DiagnosisNotOpen, diagnosis.OverrideWeakPointLine(5).Error);
        Assert.Equal(DiagnosisErrors.DiagnosisNotSubmitted, Approve(diagnosis).Error);

        Assert.Equal((final, 7, null), (diagnosis.State, diagnosis.WeakPointLine, diagnosis.CancelReason));
    }

    [Fact]
    public void AnOpenDiagnosis_IsCancelledWithOrWithoutAReason()
    {
        EducationalDiagnosis diagnosis = Started();

        Assert.True(diagnosis.Cancel(" أُحيل مرتين. ", Huda, Now).IsSuccess);

        Assert.Equal((EducationalDiagnosisState.Cancelled, "أُحيل مرتين.", Huda, Now), (diagnosis.State, diagnosis.CancelReason, diagnosis.CancelledBy, diagnosis.CancelledAt));
    }

    private static EducationalDiagnosis Started() => EducationalDiagnosis.StartFirst(Guid.NewGuid(), Guid.NewGuid(), Huda, Now);

    private static Result Approve(EducationalDiagnosis diagnosis, EligibilityOutcome outcome = EligibilityOutcome.Eligible, DateOnly? reviewDate = null) =>
        diagnosis.Approve(
            new DiagnosisFindings(new PickedEntry(Guid.NewGuid(), "DEV", "اضطرابات النمو", "Developmental disorders"), null, null, outcome, reviewDate), 129, Huda, Now);
}
