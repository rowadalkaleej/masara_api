using Catalog.Contracts.Rating;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain.Sections;

namespace Diagnosis.Application.Features.Sections;

/// <summary>What the ratings of a section mean: for a signed one what it was signed with
/// (<see cref="DiagnosisSection.RatingMeanings"/>), otherwise what the catalog says now.</summary>
internal static class RatingMeanings
{
    /// <summary>What the catalog says now.</summary>
    public static async Task<IReadOnlyList<SignedRatingMeaning>> NowAsync(this IRatingScaleDirectory ratingScale, CancellationToken ct) =>
        [.. (await ratingScale.GetAsync(ct)).Meanings.Select(m => new SignedRatingMeaning(m.From, m.To, m.NameAr, m.NameEn))];

    public static IReadOnlyList<SectionRatingMeaning> ToItems(this IReadOnlyList<SignedRatingMeaning> meanings) =>
        [.. meanings.Select(m => new SectionRatingMeaning(m.From, m.To, m.NameAr, m.NameEn))];
}
