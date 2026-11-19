using FluentValidation;
using Identity.Contracts.Auth;
using Identity.Domain.Users;

namespace Identity.Application.Features.Auth.Login;

internal sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(c => c.Email).NotEmpty().MaximumLength(ApplicationUser.EmailMaxLength);
        // Upper bound only to keep hashing cheap for absurd inputs; the policy applies when passwords are set.
        RuleFor(c => c.Password).NotEmpty().MaximumLength(256);
    }
}
