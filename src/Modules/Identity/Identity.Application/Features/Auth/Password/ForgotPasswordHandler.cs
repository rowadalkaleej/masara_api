using BuildingBlocks.Messaging;
using FluentValidation;
using Identity.Contracts.Auth;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Users;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;
using Identity.Infrastructure.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Auth.Password;

/// <summary>
/// Forgot password (BR-IAM-002 recovery). Always succeeds: an unknown or deactivated address gets no email
/// and the same answer. An active user gets a 30-minute single-use link, sent in the background so the
/// answer takes the same time either way. A second request within <see cref="Cooldown"/> sends nothing new,
/// so the address cannot be flooded.
/// </summary>
internal sealed class ForgotPasswordHandler(
    IdentityModuleDbContext db,
    PasswordLinks links,
    SecurityEventWriter events,
    TimeProvider clock) : ICommandHandler<ForgotPasswordCommand>
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

    public async Task<Result> HandleAsync(ForgotPasswordCommand command, CancellationToken ct = default)
    {
        string normalized = ApplicationUser.NormalizeEmail(command.Email);
        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        if (user is null || !user.IsActive)
        {
            events.Record(SecurityEventType.PasswordResetRequested, user?.Id, details: new { sent = false }, targetEmail: normalized);
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        DateTimeOffset since = clock.GetUtcNow() - Cooldown;
        bool recent = await db.PasswordResetTokens.AnyAsync(
            t => t.UserId == user.Id && t.Purpose == PasswordTokenPurpose.Reset && t.CreatedAt > since, ct);
        if (!recent)
        {
            await links.IssueAsync(user, PasswordTokenPurpose.Reset, issuedBy: null, ct, inBackground: true);
        }

        events.Record(SecurityEventType.PasswordResetRequested, user.Id, details: new { sent = !recent });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ForgotPasswordValidator : AbstractValidator<ForgotPasswordCommand>
{
    public ForgotPasswordValidator() =>
        RuleFor(c => c.Email).NotEmpty().MaximumLength(ApplicationUser.EmailMaxLength);
}
