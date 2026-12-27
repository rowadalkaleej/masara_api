using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

/// <summary>A goal of the IEP, as <see cref="IepGoalItem"/> has it.</summary>
public sealed record IepReviewGoal(Guid Id, IepEntry Domain, IepEntry? Subject);

/// <param name="Decision"><c>Continue</c>, <c>Change</c> or <c>Stop</c>. It is a record and changes nothing on the goal.</param>
public sealed record IepReviewDecisionItem(IepReviewGoal Goal, string Decision);

/// <param name="ChangedAt">Null while it is as it was first written.</param>
/// <param name="CanEdit">The caller wrote it and can change it.</param>
public sealed record IepReviewViewItem(IepPerson Author, string Text, DateTimeOffset WrittenAt, DateTimeOffset? ChangedAt, bool CanEdit);

/// <param name="Decisions">For each goal that the IEP showed when the review was recorded. One that came later has none, and none is asked
/// for.</param>
/// <param name="CorrectedBy">The last one who corrected it; null while nobody did.</param>
/// <param name="File">Null without one.</param>
/// <param name="EarlierFiles">Those that were replaced, the newest first, for a Supervisor; null for anyone else, who may not open them.</param>
/// <param name="Views">What care team members added, the first one first.</param>
/// <param name="CanChange">The caller corrects it, removes it and attaches a file.</param>
/// <param name="CanAddView">The caller is a care team member who has not added a view yet.</param>
public sealed record IepReviewItem(
    Guid Id,
    DateOnly ReviewedOn,
    IReadOnlyList<IepReviewDecisionItem> Decisions,
    string Recommendations,
    IepPerson RecordedBy,
    DateTimeOffset RecordedAt,
    IepPerson? CorrectedBy,
    DateTimeOffset? CorrectedAt,
    IepFileItem? File,
    IReadOnlyList<IepFileItem>? EarlierFiles,
    IReadOnlyList<IepReviewViewItem> Views,
    bool CanChange,
    bool CanAddView);

/// <param name="Items">The latest day first.</param>
/// <param name="CanRecord">The caller records one: while the IEP is Active.</param>
public sealed record IepReviews(IReadOnlyList<IepReviewItem> Items, bool CanRecord);

/// <param name="Decision">One of the names of <see cref="IepReviewDecisionItem"/>.</param>
public sealed record ReviewDecisionValues(Guid? GoalId, string? Decision);

/// <summary>What a review says, when it is recorded and with every correction.</summary>
public interface IReviewValues
{
    /// <summary>Not after today, in the branch of the student.</summary>
    DateOnly? ReviewedOn { get; }

    /// <summary>One for each goal: of a new review those that the IEP shows, and of a correction those that the review has.</summary>
    IReadOnlyList<ReviewDecisionValues>? Decisions { get; }

    string? Recommendations { get; }
}

/// <summary>By a Supervisor, on an Active IEP only.</summary>
public sealed record RecordIepReviewCommand(
    Guid Id, DateOnly? ReviewedOn, IReadOnlyList<ReviewDecisionValues>? Decisions, string? Recommendations, uint? ExpectedVersion)
    : ICommand<IepItem>, IReviewValues;

/// <summary>By a Supervisor. The review keeps the name of who recorded it, and the views stay as they are.</summary>
public sealed record CorrectIepReviewCommand(
    Guid Id, Guid ReviewId, DateOnly? ReviewedOn, IReadOnlyList<ReviewDecisionValues>? Decisions, string? Recommendations, uint? ExpectedVersion)
    : ICommand<IepItem>, IReviewValues;

/// <summary>By a Supervisor, with the views. The history keeps what all of them said.</summary>
public sealed record RemoveIepReviewCommand(Guid Id, Guid ReviewId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>A care team member adds their own view, or changes it. It names nobody, so another's view cannot be meant.</summary>
public sealed record WriteReviewViewCommand(Guid Id, Guid ReviewId, string? Text, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Attaches the file of the review. One that is there is replaced and stays as history.</summary>
public sealed record AttachReviewFileCommand(Guid Id, Guid ReviewId, string? FileName, byte[] Content, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>A command, because each opening is logged.</summary>
public sealed record OpenReviewFileCommand(Guid Id, Guid FileId) : ICommand<IepFileContent>;

/// <summary>Who opened this file, the newest first. For Supervisors.</summary>
public sealed record ListReviewFileOpeningsQuery(Guid Id, Guid FileId) : IQuery<IReadOnlyList<IepFileOpeningItem>>;
