using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal abstract class ReviewValidator<T> : AbstractValidator<T>
    where T : IReviewValues
{
    protected ReviewValidator()
    {
        RuleFor(c => c.ReviewedOn).NotNull();
        RuleFor(c => c.Recommendations).NotEmpty().MaximumLength(Written.NoteMaxLength);
        RuleFor(c => c.Decisions).NotNull()
            .Must(d => d is null || d.Where(x => x is not null).GroupBy(x => x.GoalId).All(g => g.Count() == 1)).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleForEach(c => c.Decisions).NotNull().ChildRules(decision =>
        {
            decision.RuleFor(d => d.GoalId).NotNull();
            decision.RuleFor(d => d.Decision).IsNameOf<ReviewDecisionValues, ReviewDecision>();
        });
    }
}

/// <summary>What a change of a review is decided on. The caller holds the lock of the student's IEPs.</summary>
internal sealed class ReviewEditReads(IepDbContext db, IepServiceReads dates)
{
    /// <summary>With its decisions and views; null when the IEP has no such review.</summary>
    public Task<IepReview?> FindAsync(IepToChange edit, Guid reviewId, CancellationToken ct)
    {
        Guid iepId = edit.Iep.Id;
        return db.Reviews.Include(r => r.Decisions).Include(r => r.Views).AsSplitQuery().SingleOrDefaultAsync(r => r.Id == reviewId && r.IepId == iepId, ct);
    }

    /// <param name="goalIds">The goals that the review needs a decision for.</param>
    public async Task<Result<ReviewTerms>> TermsAsync(IepToChange edit, IReviewValues values, IReadOnlyList<Guid> goalIds, CancellationToken ct)
    {
        if (values.ReviewedOn > await dates.TodayAsync(edit.Rights.Student!, ct))
        {
            return IepErrors.ReviewInFuture;
        }

        var decisions = values.Decisions!.ToDictionary(d => d.GoalId!.Value, d => Enum.Parse<ReviewDecision>(d.Decision!));
        return decisions.Keys.ToHashSet().SetEquals(goalIds)
            ? new ReviewTerms(values.ReviewedOn!.Value, values.Recommendations!.Trim(), decisions)
            : IepErrors.ReviewDecisionPerGoal(goalIds);
    }
}

internal sealed class RecordIepReviewValidator : ReviewValidator<RecordIepReviewCommand>;

internal sealed class RecordIepReviewHandler(IepDbContext db, IepEditWrites edits, ReviewEditReads reviews) : ICommandHandler<RecordIepReviewCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RecordIepReviewCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (found.Value!.Iep.Status != IepStatus.Active)
        {
            return IepErrors.ReviewOnActiveOnly;
        }

        IReadOnlyList<IepGoal> goals = found.Value.Iep.ShownGoals();
        Result<ReviewTerms> terms = await reviews.TermsAsync(found.Value, command, [.. goals.Select(g => g.Id)], ct);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        return await edits.SaveAsync(found.Value, IepHistoryKind.ReviewRecorded, Record, ct);

        IReadOnlyList<IepChange> Record(IndividualPlan iep, DateTimeOffset now)
        {
            var review = IepReview.Of(iep.Id, terms.Value!, edits.UserId, now);
            db.Reviews.Add(review);
            return iep.Changed(review.Added(goals), now);
        }
    }
}

internal sealed class CorrectIepReviewValidator : ReviewValidator<CorrectIepReviewCommand>;

internal sealed class CorrectIepReviewHandler(IepEditWrites edits, ReviewEditReads reviews) : ICommandHandler<CorrectIepReviewCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(CorrectIepReviewCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (await reviews.FindAsync(found.Value!, command.ReviewId, ct) is not { } review)
        {
            return IepErrors.ReviewNotFound;
        }

        IReadOnlyList<IepGoal> goals = IndividualPlan.InOrder(found.Value!.Iep.Goals);
        Result<ReviewTerms> terms = await reviews.TermsAsync(found.Value, command, [.. review.InOrder(goals).Select(d => d.Goal.Id)], ct);
        return terms.IsFailure
            ? terms.Error
            : await edits.SaveAsync(
                found.Value, IepHistoryKind.ReviewCorrected, (i, now) => i.Changed(review.Correct(terms.Value!, goals, edits.UserId, now), now), ct);
    }
}

/// <summary>Also a review that has views: one that was recorded by mistake can always go. The file is kept with its log, as every file of an
/// IEP is.</summary>
internal sealed class RemoveIepReviewHandler(IepDbContext db, IepEditWrites edits, ReviewEditReads reviews, IepReads ieps)
    : ICommandHandler<RemoveIepReviewCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveIepReviewCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (await reviews.FindAsync(found.Value!, command.ReviewId, ct) is not { } review)
        {
            return IepErrors.ReviewNotFound;
        }

        IReadOnlyDictionary<Guid, IepValue> authors = await ieps.NamesAsync(review.Views.Select(v => v.AuthorId), ct);
        List<ReviewFile> files = await db.ReviewFiles.Where(f => f.ReviewId == review.Id).ToListAsync(ct);
        string? fileName = files.Find(f => f.ReplacedAt is null)?.FileName;
        return await edits.SaveAsync(found.Value!, IepHistoryKind.ReviewRemoved, Remove, ct);

        IReadOnlyList<IepChange> Remove(IndividualPlan iep, DateTimeOffset now)
        {
            IReadOnlyList<IepChange> changes = review.Removed(IndividualPlan.InOrder(iep.Goals), authors, fileName);
            files.ForEach(f => f.LeaveReview(now));
            db.Reviews.Remove(review);
            return iep.Changed(changes, now);
        }
    }
}

internal sealed class WriteReviewViewValidator : AbstractValidator<WriteReviewViewCommand>
{
    public WriteReviewViewValidator() => RuleFor(c => c.Text).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class WriteReviewViewHandler(IepEditWrites edits, ReviewEditReads reviews, IepReads ieps) : ICommandHandler<WriteReviewViewCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(WriteReviewViewCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindToWriteReviewViewAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (await reviews.FindAsync(found.Value!, command.ReviewId, ct) is not { } review)
        {
            return IepErrors.ReviewNotFound;
        }

        (string text, IepValue author) = (command.Text!.Trim(), await ieps.NameAsync(edits.UserId, ct));
        return await edits.SaveAsync(
            found.Value!, IepHistoryKind.ReviewViewWritten, (i, now) => i.Changed(review.WriteView(edits.UserId, author, text, now), now), ct);
    }
}

internal sealed class AttachReviewFileValidator : AbstractValidator<AttachReviewFileCommand>
{
    public AttachReviewFileValidator() => RuleFor(c => c.Content).NotEmpty().OverridePropertyName("file");
}

internal sealed class AttachReviewFileHandler(IepEditWrites edits, ReviewEditReads reviews, IepFileWrites files)
    : ICommandHandler<AttachReviewFileCommand, IepItem>
{
    private static readonly IepFileKind Kind =
        new("review", ReviewFile.Field, IepHistoryKind.ReviewFileAttached, IepErrors.ReviewFileTooLarge, IepErrors.ReviewFileType);

    public async Task<Result<IepItem>> HandleAsync(AttachReviewFileCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        return await reviews.FindAsync(found.Value!, command.ReviewId, ct) is not { } review
            ? IepErrors.ReviewNotFound
            : await files.AttachAsync(
                found.Value!, command.FileName, command.Content, Kind, ct,
                new IepFilePlace<ReviewFile>(f => f.ReviewId == command.ReviewId, () => ReviewFile.Of(command.ReviewId), review.Name));
    }
}

internal sealed class OpenReviewFileHandler(IepFileReads files) : ICommandHandler<OpenReviewFileCommand, IepFileContent>
{
    public Task<Result<IepFileContent>> HandleAsync(OpenReviewFileCommand command, CancellationToken ct = default) =>
        files.OpenAsync<ReviewFile, ReviewFileOpening>(command.Id, command.FileId, IepErrors.ReviewFileNotFound, ct);
}

internal sealed class ListReviewFileOpeningsHandler(IepFileReads files) : IQueryHandler<ListReviewFileOpeningsQuery, IReadOnlyList<IepFileOpeningItem>>
{
    public Task<Result<IReadOnlyList<IepFileOpeningItem>>> HandleAsync(ListReviewFileOpeningsQuery query, CancellationToken ct = default) =>
        files.OpeningsAsync<ReviewFile, ReviewFileOpening>(query.Id, query.FileId, IepErrors.ReviewFileNotFound, ct);
}
