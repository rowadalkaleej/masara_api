using System.Globalization;
using Students.Domain.Erasure;
using Students.Domain.Students;

namespace Students.UnitTests;

/// <summary>Until when a student's data is kept, and who may ask for an erasure (masara_docs, ADR 1).</summary>
public class ErasureRuleTests
{
    private static readonly KeepingPeriods Periods = new(5, 10, 1);

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2031-06-30", false, false)]
    [InlineData("2031-07-01", true, false)]
    [InlineData("2036-06-30", true, false)]
    [InlineData("2036-07-01", true, true)]
    public void AStudentWhoLeft_IsKeptThroughTheLastDayOfEachPeriod(string today, bool rest, bool medical)
    {
        foreach (string status in new[] { "Withdrawn", "Transferred", "Graduated" })
        {
            var kept = KeptUntil.Of(Enum.Parse<StudentStatus>(status), true, Day("2026-06-30"), null, Periods);
            Assert.Equal((rest, medical), (kept.RestEndedBy(Day(today)), kept.MedicalEndedBy(Day(today))));
        }
    }

    [Fact]
    public void AnApplicant_IsKeptAYearAfterTheLastChange_AndAllOfItGoesTogether()
    {
        var kept = KeptUntil.Of(StudentStatus.Applicant, false, null, Day("2026-02-10"), Periods);
        Assert.Equal((Day("2027-02-10"), Day("2027-02-10")), (kept.Rest, kept.Medical));
    }

    [Fact]
    public void WhoIsAtTheSchool_OrHasNoKnownDay_IsNeverDue()
    {
        KeptUntil[] never =
        [
            // Not even with a day that should not be there.
            KeptUntil.Of(StudentStatus.Active, true, Day("2000-01-01"), Day("2000-01-01"), Periods),
            KeptUntil.Of(StudentStatus.Suspended, true, Day("2000-01-01"), Day("2000-01-01"), Periods),
            KeptUntil.Of(StudentStatus.Withdrawn, true, null, Day("2000-01-01"), Periods),
            KeptUntil.Of(StudentStatus.Applicant, false, Day("2000-01-01"), null, Periods),
            // Was here once and applied again: no applicant who never enrolled.
            KeptUntil.Of(StudentStatus.Applicant, true, null, Day("2000-01-01"), Periods),
        ];
        Assert.All(never, k => Assert.False(k.RestEndedBy(DateOnly.MaxValue) || k.MedicalEndedBy(DateOnly.MaxValue)));
    }

    [Theory]
    [InlineData("G9", 17, false)]
    [InlineData("G10", 14, true)]
    [InlineData("G12", 18, true)]
    [InlineData("KG2", 5, false)]
    [InlineData("VOC", 14, false)]
    [InlineData("VOC", 15, true)]
    [InlineData("G13", 14, false)]
    [InlineData(null, 14, false)]
    [InlineData(null, 15, true)]
    public void AStudentAsksFromGrade10_OrFrom15WhenTheGradeDoesNotSayItsNumber(string? grade, int age, bool may) =>
        Assert.Equal(may, ErasureAge.StudentMayAsk(grade, age));

    [Fact]
    public void ARequest_IsDueAfter30Days_AndCanBeExtendedOnlyBeforeThatDay()
    {
        var request = ErasureRequest.Record(Guid.NewGuid(), ErasureAsker.Student, null, null, null, null, Day("2026-12-28"), null, DateTimeOffset.UnixEpoch);
        Assert.Equal((Day("2027-01-27"), 30, 0, -3),
            (request.DueOn, request.DaysLeft(Day("2026-12-28")), request.DaysLeft(Day("2027-01-27")), request.DaysLeft(Day("2027-01-30"))));
        Assert.True(request.CanBeExtendedOn(Day("2027-01-26")));
        Assert.False(request.CanBeExtendedOn(Day("2027-01-27")));

        request.Extend(30, "why", tell: false, null, DateTimeOffset.UnixEpoch);
        Assert.Equal(Day("2027-02-26"), request.DueOn);
    }

    [Fact]
    public void WhoWasActiveOrLeftOnce_StaysSo_AndTheLastDayOfLeavingIsKept()
    {
        DateTimeOffset first = DateTimeOffset.UnixEpoch;
        Student applicant = Registered(StudentStatus.Applicant, first);
        Assert.False(applicant.HasAttended);

        // Active without ever having an enrolment.
        applicant.SetStatus(StudentStatus.Active, first);
        Assert.True(applicant.HasAttended);
        applicant.SetStatus(StudentStatus.Withdrawn, first.AddDays(1));
        applicant.SetStatus(StudentStatus.Applicant, first.AddDays(2));
        Assert.Equal((true, null, first.AddDays(1)), (applicant.HasAttended, applicant.LeftAt, applicant.LastLeftAt));

        applicant.SetStatus(StudentStatus.Graduated, first.AddDays(3));
        Assert.Equal(first.AddDays(3), applicant.LastLeftAt);
        Assert.True(Registered(StudentStatus.Transferred, first).HasAttended);
    }

    private static Student Registered(StudentStatus status, DateTimeOffset now) => Student.Register(
        Guid.NewGuid(),
        new StudentPersonal(FourPartName.Empty, FourPartName.Empty, StudentGender.Male, Guid.NewGuid(), StudentIdType.Other, "1", null, null, PassportInfo.Empty,
            Day("2015-01-01"), null, null, null, null, null, null, null, null, null, null, null, SharedKernel.People.NationalAddress.Empty, null, SocialResearch.Empty,
            NoorRecord.Empty, null),
        status, null, now);
}
