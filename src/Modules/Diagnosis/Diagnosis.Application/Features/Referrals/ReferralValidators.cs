using Diagnosis.Contracts.Referrals;
using Diagnosis.Domain.Referrals;
using FluentValidation;

namespace Diagnosis.Application.Features.Referrals;

internal sealed class SendReferralValidator : AbstractValidator<SendReferralCommand>
{
    public SendReferralValidator()
    {
        RuleFor(c => c.StudentId).NotEmpty();
        RuleFor(c => c.Report).NotEmpty().MaximumLength(Referral.ReportMaxLength);
    }
}

internal sealed class DeclineReferralValidator : AbstractValidator<DeclineReferralCommand>
{
    public DeclineReferralValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Referral.ReasonMaxLength);
}

internal sealed class ListReferralsValidator : AbstractValidator<ListReferralsQuery>
{
    public ListReferralsValidator() => RuleFor(q => q.State).Must(ReferralStates.IsKnown).WithErrorCode("validation.invalid");
}

internal sealed class ListMyReferralsValidator : AbstractValidator<ListMyReferralsQuery>
{
    public ListMyReferralsValidator() => RuleFor(q => q.State).Must(ReferralStates.IsKnown).WithErrorCode("validation.invalid");
}

internal static class ReferralStates
{
    /// <summary>A state by name (a number is not one), or no filter.</summary>
    public static bool IsKnown(string? state) =>
        state is null || Enum.GetNames<ReferralState>().Contains(state, StringComparer.OrdinalIgnoreCase);
}
