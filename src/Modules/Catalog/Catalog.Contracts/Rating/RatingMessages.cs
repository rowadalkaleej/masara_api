using BuildingBlocks.Messaging;

namespace Catalog.Contracts.Rating;

/// <summary>The 0 to 10 scale with what its numbers mean, as independence levels.</summary>
public sealed record GetRatingScaleQuery : IQuery<RatingScale>;

/// <summary>The same for the module that rates with it.</summary>
public interface IRatingScaleDirectory
{
    Task<RatingScale> GetAsync(CancellationToken ct = default);
}

public sealed record RatingScale(int Lowest, int Highest, IReadOnlyList<RatingMeaning> Meanings);

/// <summary>What the ratings <see cref="From"/> to <see cref="To"/> mean. <see cref="Version"/> is the <c>If-Match</c>
/// token of an edit.</summary>
public sealed record RatingMeaning(Guid Id, int From, int To, string NameAr, string NameEn, bool IsReviewed, uint Version);
