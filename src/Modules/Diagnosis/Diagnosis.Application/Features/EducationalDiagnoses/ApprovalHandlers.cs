using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Validation;
using Catalog.Contracts.MedicalDiagnoses;
using Diagnosis.Application.Features.MedicalDiagnoses;
using Diagnosis.Application.Features.Sections;
using Diagnosis.Contracts;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

internal sealed class GetDiagnosisReviewHandler(DiagnosisDbContext db, EducationalDiagnosisReads diagnoses, StudentAgeReads ages, PeopleReads people)
    : IQueryHandler<GetDiagnosisReviewQuery, DiagnosisReview>
{
    public async Task<Result<DiagnosisReview>> HandleAsync(GetDiagnosisReviewQuery query, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await diagnoses.FindAsSupervisorAsync(query.Id, DiagnosisErrors.DiagnosisSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        EducationalDiagnosis diagnosis = found.Value!;
        if (diagnosis.State != EducationalDiagnosisState.Submitted)
        {
            return DiagnosisErrors.DiagnosisNotSubmitted;
        }

        List<DiagnosisSection> sections = await SectionReads.OfDiagnoses(db.Sections.AsNoTracking(), [diagnosis.Id]).ToListAsync(ct);
        Guid[] ids = [.. sections.Select(s => s.Id)];
        List<Guid> fromOutside = await db.OutsideReports.Where(r => ids.Contains(r.SectionId) && r.ReplacedAt == null).Select(r => r.SectionId).ToListAsync(ct);
        List<MedicalDiagnosis> medical = await db.MedicalDiagnoses.AsNoTracking()
            .Where(d => d.StudentId == diagnosis.StudentId && d.State == MedicalDiagnosisState.Current).OrderBy(d => d.EnteredAt).ThenBy(d => d.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(
            sections.SelectMany(s => s.CurrentItems.Select(i => i.Proposal?.ProposedBy).Append(s.SignedBy)), ct);
        var review = ApprovalReview.Of(sections, diagnosis.WeakPointLine, await ages.InMonthsAsync(diagnosis, ct));
        return new DiagnosisReview(
            diagnosis.Id, diagnosis.Version, (await people.StudentsAsync([diagnosis.StudentId], ct))[diagnosis.StudentId], diagnosis.WeakPointLine,
            [.. medical.DistinctBy(d => d.CategoryId).Select(d => new CatalogName(d.CategoryId, d.CategoryCode, d.CategoryNameAr, d.CategoryNameEn))],
            [
                .. sections.Select(s => new ReviewSection(
                    s.Id, SectionReads.DisciplineOf(s), actors[s.SignedBy!.Value], s.SignedAt!.Value, fromOutside.Contains(s.Id), s.Strengths, s.Needs,
                    [.. review.ItemsOf(s).Select(r => ToItem(r, actors))])),
            ]);
    }

    private static ReviewItem ToItem(ReviewedItem reviewed, IReadOnlyDictionary<Guid, DiagnosisActor> actors)
    {
        SectionSkillItem i = reviewed.Item;
        return new ReviewItem(
            i.Id, i.NameAr, i.NameEn, i.Type.ToString(), SectionReads.SkillAreaOf(i), SectionReads.UnitOf(i), i.Target, i.Direction?.ToString(), i.Rating,
            i.Value, i.YesNo?.ToString(), reviewed.IsWeakPoint, SectionReads.ProposalOf(i, actors));
    }
}

/// <summary>Only what the form can get wrong. What the diagnosis itself refuses has a code of its own, from the handler.</summary>
internal sealed class ApproveEducationalDiagnosisValidator : AbstractValidator<ApproveEducationalDiagnosisCommand>
{
    public ApproveEducationalDiagnosisValidator()
    {
        RuleFor(c => c.Degree).Must(EnumNames.Has<DiagnosisDegree>).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleFor(c => c.Outcome).Must(EnumNames.Has<EligibilityOutcome>).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleFor(c => c.Recommendations).MaximumLength(EducationalDiagnosis.RecommendationsMaxLength);
        RuleFor(c => c.Decisions).NotNull();
        RuleForEach(c => c.Decisions).NotNull().SetValidator(new DecisionValidator());
    }

    private sealed class DecisionValidator : AbstractValidator<DecisionInput>
    {
        public DecisionValidator()
        {
            RuleFor(d => d.ItemId).NotEmpty();
            RuleFor(d => d.Decision).NotNull().Must(EnumNames.Has<ProposedDecision>).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(d => d.Priority).Must(SignSectionValidator.IsPriority).WithErrorCode(ValidationErrorCodes.Range)
                .WithMessage(SignSectionValidator.PriorityMessage);
            RuleFor(d => d.Note).MaximumLength(DiagnosisSection.NoteMaxLength);
            RuleFor(d => d.IsNoteInternal).NotNull();
        }
    }
}

/// <summary>Confirms the decisions and records the result under the caller's own name, all in one transaction. The weak points
/// are worked out again from the stored answers, so the decisions are checked against what is there now.</summary>
internal sealed class ApproveEducationalDiagnosisHandler(
    DiagnosisDbContext db, EducationalDiagnosisReads diagnoses, StudentAgeReads ages, IMedicalDiagnosisDirectory catalog, DiagnosisAccess access,
    TodayReads today, TimeProvider clock)
    : ICommandHandler<ApproveEducationalDiagnosisCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(ApproveEducationalDiagnosisCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await diagnoses.FindToApproveAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        EducationalDiagnosis diagnosis = found.Value!;
        Result<DiagnosisFindings> findings = await FindingsAsync(command, diagnosis.StudentId, ct);
        if (findings.IsFailure)
        {
            return findings.Error;
        }

        DateTimeOffset now = clock.GetUtcNow();
        int age = await ages.InMonthsAsync(diagnosis, ct);
        List<DiagnosisSection> sections = await SectionReads.OfDiagnoses(db.Sections, [diagnosis.Id]).ToListAsync(ct);
        Result confirmed = ApprovalReview.Of(sections, diagnosis.WeakPointLine, age).Confirm(
            [
                .. command.Decisions!.Select(d => new DecidedItem(
                    d.ItemId!.Value, Enum.Parse<ProposedDecision>(d.Decision!), (int?)d.Priority, d.Note, d.IsNoteInternal!.Value)),
            ], access.UserId, now);
        if (confirmed.IsFailure)
        {
            return confirmed.Error;
        }

        diagnosis.Approve(findings.Value!, age, access.UserId, now);
        db.Outbox().Enqueue(new EducationalDiagnosisApproved(
            Guid.CreateVersion7(), now, diagnosis.Id, diagnosis.StudentId, diagnosis.Purpose.ToString(), diagnosis.Outcome!, access.UserId));
        await db.SaveChangesAsync(ct);
        return await diagnoses.ItemAsync(diagnosis, ct);
    }

    /// <summary>The result as it was sent. Its category is not deleted from the catalog before this is saved.</summary>
    private async Task<Result<DiagnosisFindings>> FindingsAsync(ApproveEducationalDiagnosisCommand command, Guid studentId, CancellationToken ct)
    {
        if (command.CategoryId is not { } categoryId)
        {
            return DiagnosisErrors.CategoryRequired;
        }

        if (command.Outcome is null)
        {
            return DiagnosisErrors.OutcomeRequired;
        }

        EligibilityOutcome outcome = Enum.Parse<EligibilityOutcome>(command.Outcome);
        if (command.ReviewDate is { } reviewDate)
        {
            if (outcome != EligibilityOutcome.UnderObservation)
            {
                return DiagnosisErrors.ReviewDateNotAllowed;
            }

            if (reviewDate < await today.ForStudentAsync(studentId, ct))
            {
                return DiagnosisErrors.ReviewDateInPast;
            }
        }

        return (await catalog.KeepOfferedCategoriesAsync([categoryId], ct)).SingleOrDefault() is { } category
            ? new DiagnosisFindings(
                new PickedEntry(category.Id, category.Code, category.NameAr, category.NameEn),
                command.Degree is { } degree ? Enum.Parse<DiagnosisDegree>(degree) : null, command.Recommendations, outcome, command.ReviewDate)
            : DiagnosisErrors.CategoryNotOffered;
    }
}
