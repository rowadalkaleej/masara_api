using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>What a Supervisor decides about a goal in a review. It is a record: nothing on the goal or its objectives changes by it. Stored and
/// sent by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum ReviewDecision
{
    Continue,
    Change,
    Stop,
}

/// <param name="Decisions">By goal.</param>
internal sealed record ReviewTerms(DateOnly ReviewedOn, string Recommendations, IReadOnlyDictionary<Guid, ReviewDecision> Decisions);

/// <summary>A Supervisor's record of how an Active IEP is going (glossary: IEP review). An IEP can have several, and needs none. It is for
/// staff: the guardian never sees it.</summary>
internal sealed class IepReview : IAuditable
{
    private readonly List<IepReviewDecision> decisions = [];
    private readonly List<IepReviewView> views = [];

    private IepReview()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public DateOnly ReviewedOn { get; private set; }

    [AuditIgnore]
    public string Recommendations { get; private set; } = string.Empty;

    /// <summary>It stays the same when somebody else corrects the review.</summary>
    public Guid RecordedBy { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>The last correction; null while there is none.</summary>
    public Guid? CorrectedBy { get; private set; }
    public DateTimeOffset? CorrectedAt { get; private set; }

    /// <summary>One for each goal that the IEP showed when the review was recorded.</summary>
    public IReadOnlyList<IepReviewDecision> Decisions => decisions;

    /// <summary>What care team members added, one for each.</summary>
    public IReadOnlyList<IepReviewView> Views => views;

    /// <summary>What the history calls the review: an IEP can have several.</summary>
    public IepValue Name => IepValue.Of(ReviewedOn)!;

    private ServiceValue[] Values => [ServiceValue.Of("reviewedOn", ReviewedOn), ServiceValue.Of("recommendations", Recommendations)];

    public static IepReview Of(Guid iepId, ReviewTerms terms, Guid by, DateTimeOffset now)
    {
        IepReview review = new()
        {
            Id = Guid.CreateVersion7(),
            IepId = iepId,
            ReviewedOn = terms.ReviewedOn,
            Recommendations = terms.Recommendations,
            RecordedBy = by,
            RecordedAt = now,
        };
        review.decisions.AddRange(terms.Decisions.Select(d => IepReviewDecision.Of(review.Id, d.Key, d.Value)));
        return review;
    }

    /// <summary>What a new review brings to the history.</summary>
    /// <param name="goals">Of the IEP, in its order.</param>
    public IReadOnlyList<IepChange> Added(IReadOnlyList<IepGoal> goals) =>
    [
        .. ServiceValue.Added(Values, Name),
        .. InOrder(goals).Select(d => new IepChange("decision", null, IepValue.Of(d.Decision.Decision.ToString()), Within(d.Goal.Name, Name))),
    ];

    /// <summary>All that it said, once it is taken off the IEP.</summary>
    /// <param name="goals">Of the IEP, in its order.</param>
    /// <param name="authors">The names of who added a view.</param>
    /// <param name="fileName">Null without a file.</param>
    public IReadOnlyList<IepChange> Removed(IReadOnlyList<IepGoal> goals, IReadOnlyDictionary<Guid, IepValue> authors, string? fileName) =>
    [
        .. Added(goals).Select(c => c with { Before = c.After, After = null }),
        .. views.OrderBy(v => v.WrittenAt).ThenBy(v => v.Id).Select(v => new IepChange("view", IepValue.Of(v.Text), null, Within(authors[v.AuthorId], Name))),
        .. fileName is null ? Array.Empty<IepChange>() : [new IepChange(ReviewFile.Field, IepValue.Of(fileName), null, Name)],
    ];

    /// <param name="terms">With a decision for the same goals.</param>
    /// <param name="goals">Of the IEP, in its order.</param>
    /// <returns>What changed: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> Correct(ReviewTerms terms, IReadOnlyList<IepGoal> goals, Guid by, DateTimeOffset now)
    {
        (ServiceValue[] before, IepValue name) = (Values, Name);
        (ReviewedOn, Recommendations) = (terms.ReviewedOn, terms.Recommendations);
        List<IepChange> changes = [.. ServiceValue.Changed(before, Values, name)];
        foreach ((IepReviewDecision decision, IepGoal goal) in InOrder(goals))
        {
            (ReviewDecision old, ReviewDecision next) = (decision.Decision, terms.Decisions[goal.Id]);
            if (old != next)
            {
                decision.Take(next);
                changes.Add(new IepChange("decision", IepValue.Of(old.ToString()), IepValue.Of(next.ToString()), Within(goal.Name, name)));
            }
        }

        (CorrectedBy, CorrectedAt) = changes.Count > 0 ? (by, now) : (CorrectedBy, CorrectedAt);
        return changes;
    }

    /// <summary>A care team member adds their view, or changes the one they have.</summary>
    /// <param name="author">Their name, as the history shows it.</param>
    public IReadOnlyList<IepChange> WriteView(Guid by, IepValue author, string text, DateTimeOffset now)
    {
        IepReviewView? own = views.SingleOrDefault(v => v.AuthorId == by);
        string? before = own?.Text;
        if (before == text)
        {
            return [];
        }

        if (own is null)
        {
            views.Add(IepReviewView.Of(Id, by, text, now));
        }
        else
        {
            own.Rewrite(text, now);
        }

        return [new IepChange("view", IepValue.Of(before), IepValue.Of(text), Within(author, Name))];
    }

    /// <summary>The decisions with their goals, in the order of the goals.</summary>
    public IEnumerable<(IepReviewDecision Decision, IepGoal Goal)> InOrder(IReadOnlyList<IepGoal> goals) =>
        goals.Join(decisions, g => g.Id, d => d.GoalId, (g, d) => (d, g));

    /// <summary>A goal or a person, with the review it is about: "Communication (2030-01-15)".</summary>
    private static IepValue Within(IepValue part, IepValue review) => new(null, $"{part.Ar} ({review.Value})", $"{part.En} ({review.Value})");
}

/// <summary>The decision for one goal. A goal of an IEP never changes its names and is never deleted, so they are read from it.</summary>
internal sealed class IepReviewDecision : IAuditable
{
    private IepReviewDecision()
    {
    }

    public Guid Id { get; private set; }
    public Guid ReviewId { get; private set; }
    public Guid GoalId { get; private set; }
    public ReviewDecision Decision { get; private set; }

    public static IepReviewDecision Of(Guid reviewId, Guid goalId, ReviewDecision decision) =>
        new() { Id = Guid.CreateVersion7(), ReviewId = reviewId, GoalId = goalId, Decision = decision };

    public void Take(ReviewDecision next) => Decision = next;
}

/// <summary>What a care team member thinks of how the IEP is going. Only they change it.</summary>
internal sealed class IepReviewView : IAuditable
{
    private IepReviewView()
    {
    }

    public Guid Id { get; private set; }
    public Guid ReviewId { get; private set; }
    public Guid AuthorId { get; private set; }

    [AuditIgnore]
    public string Text { get; private set; } = string.Empty;
    public DateTimeOffset WrittenAt { get; private set; }

    /// <summary>Null while it is as it was first written.</summary>
    public DateTimeOffset? ChangedAt { get; private set; }

    public static IepReviewView Of(Guid reviewId, Guid by, string text, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), ReviewId = reviewId, AuthorId = by, Text = text, WrittenAt = now };

    public void Rewrite(string text, DateTimeOffset now) => (Text, ChangedAt) = (text, now);
}

/// <summary>The file of a review. A review has one at a time.</summary>
internal sealed class ReviewFile : IepFile
{
    /// <summary>Of its changes in the history.</summary>
    public const string Field = "reviewFile";

    /// <summary>Null once the review was removed. The file is kept, with its log.</summary>
    public Guid? ReviewId { get; private set; }

    public static ReviewFile Of(Guid reviewId) => new() { ReviewId = reviewId };

    public void LeaveReview(DateTimeOffset now)
    {
        ReviewId = null;
        if (ReplacedAt is null)
        {
            Replace(now);
        }
    }
}

internal sealed class ReviewFileOpening : IepFileOpening;
