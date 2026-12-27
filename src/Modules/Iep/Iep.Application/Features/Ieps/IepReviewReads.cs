using BuildingBlocks;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <summary>The reviews of an IEP as the API shows them, to everyone who reads the IEP. It never says that one is missing.</summary>
internal sealed class IepReviewReads(IepDbContext db, IUserDirectory users, ICurrentUser user)
{
    /// <param name="iep">With its goals.</param>
    /// <param name="access">The caller's, to the student of the IEP.</param>
    public async Task<IepReviews> ItemAsync(IndividualPlan iep, StudentIepRights access, CancellationToken ct)
    {
        bool supervises = access.Right == IepRight.Change;
        List<IepReview> reviews = await db.Reviews.AsNoTracking().Include(r => r.Decisions).Include(r => r.Views).AsSplitQuery()
            .Where(r => r.IepId == iep.Id).OrderByDescending(r => r.ReviewedOn).ThenByDescending(r => r.RecordedAt).ThenByDescending(r => r.Id).ToListAsync(ct);
        ILookup<Guid?, ReviewFile> files = (await db.ReviewFiles.AsNoTracking()
            .Where(f => f.IepId == iep.Id && f.ReviewId != null && (supervises || f.ReplacedAt == null)).ToListAsync(ct)).ToLookup(f => f.ReviewId);
        IEnumerable<Guid?> named =
        [
            .. reviews.SelectMany(r => new[] { r.RecordedBy, r.CorrectedBy }), .. reviews.SelectMany(r => r.Views).Select(v => (Guid?)v.AuthorId),
            .. files.SelectMany(f => f).Select(f => (Guid?)f.AttachedBy),
        ];
        var people = (await users.GetManyAsync(named.OfType<Guid>().Distinct(), ct)).ToDictionary(u => u.Id, IepServiceReads.PersonOf);
        IReadOnlyList<IepGoal> goals = IndividualPlan.InOrder(iep.Goals);
        bool canWriteView = iep.IsOpen && access.MayWriteReviewView;

        return new IepReviews([.. reviews.Select(ItemOf)], supervises && iep.Status == IepStatus.Active);

        IepReviewItem ItemOf(IepReview r)
        {
            (IepFileItem? file, IReadOnlyList<IepFileItem>? earlier) = IepFileReads.ItemsOf(files[r.Id], supervises, people);
            return new IepReviewItem(
                r.Id, r.ReviewedOn, [.. r.InOrder(goals).Select(d => new IepReviewDecisionItem(GoalOf(d.Goal), d.Decision.Decision.ToString()))], r.Recommendations,
                people[r.RecordedBy], r.RecordedAt, r.CorrectedBy is { } by ? people[by] : null, r.CorrectedAt, file, earlier,
                [
                    .. r.Views.OrderBy(v => v.WrittenAt).ThenBy(v => v.Id).Select(v => new IepReviewViewItem(
                        people[v.AuthorId], v.Text, v.WrittenAt, v.ChangedAt, canWriteView && v.AuthorId == user.UserId)),
                ],
                CanChange: supervises && iep.IsOpen, CanAddView: canWriteView && r.Views.All(v => v.AuthorId != user.UserId));
        }
    }

    private static IepReviewGoal GoalOf(IepGoal goal) =>
        new(goal.Id, IepReads.Entry(goal.Domain), goal.Subject is { } subject ? IepReads.Entry(subject) : null);
}
