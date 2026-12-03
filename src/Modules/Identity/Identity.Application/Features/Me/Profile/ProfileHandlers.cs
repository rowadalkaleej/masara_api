using BuildingBlocks;
using BuildingBlocks.Behaviors;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using FluentValidation;
using Identity.Application.Features.Users;
using Identity.Contracts.Me;
using Identity.Contracts.Users;
using Identity.Domain;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Sessions;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Me.Profile;

internal static class MeMapping
{
    public static MeResponse ToMe(this ApplicationUser u) => new(
        u.Id, u.FullName, u.Email ?? string.Empty, u.PhoneNumber, u.PreferredLanguage, u.ProfileImageKey != null, u.MustChangePassword, u.FullNameEn);
}

internal sealed class UpdateMeHandler(IdentityModuleDbContext db, ICurrentUser currentUser) : ICommandHandler<UpdateMeCommand, MeResponse>
{
    public async Task<Result<MeResponse>> HandleAsync(UpdateMeCommand command, CancellationToken ct = default)
    {
        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.Id == currentUser.UserId, ct);
        if (user is null)
        {
            return IdentityErrors.UserNotFound;
        }

        user.UpdateProfile(command.FullName, command.PhoneNumber, command.PreferredLanguage);
        user.SetFullNameEn(command.FullNameEn);
        await db.SaveChangesAsync(ct);
        return user.ToMe();
    }
}

internal sealed class UpdateMeValidator : AbstractValidator<UpdateMeCommand>
{
    public UpdateMeValidator()
    {
        RuleFor(c => c.FullName).NotEmpty().MaximumLength(ApplicationUser.FullNameMaxLength);
        RuleFor(c => c.FullNameEn).MaximumLength(ApplicationUser.FullNameMaxLength);
        RuleFor(c => c.PhoneNumber).MaximumLength(32);
        RuleFor(c => c.PreferredLanguage).Must(l => l is null or "ar" or "en").WithErrorCode("validation.invalid");
    }
}

/// <summary>Stores the new image first and deletes the old one only after the change has committed, so a
/// failure never leaves the profile pointing at a deleted file.</summary>
internal sealed class SetMyImageHandler(IdentityModuleDbContext db, ICurrentUser currentUser, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<SetMyImageCommand, MeResponse>
{
    public async Task<Result<MeResponse>> HandleAsync(SetMyImageCommand command, CancellationToken ct = default)
    {
        if (command.Content.Length > SetMyImageCommand.MaxBytes)
        {
            return IdentityErrors.ImageTooLarge;
        }

        if (ImageContentSniffer.Detect(command.Content.AsSpan(0, Math.Min(command.Content.Length, ImageContentSniffer.HeaderLength))) is not { } contentType)
        {
            return IdentityErrors.ImageType;
        }

        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.Id == currentUser.UserId, ct);
        if (user is null)
        {
            return IdentityErrors.UserNotFound;
        }

        string? previous = user.ProfileImageKey;
        using MemoryStream content = new(command.Content, writable: false);
        string key = await files.SaveAsync(content, contentType, ct);
        user.SetProfileImage(key);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await files.DeleteAsync(key, CancellationToken.None);
            throw;
        }

        if (previous is not null)
        {
            afterCommit.Add(() => files.DeleteAsync(previous, CancellationToken.None));
        }

        return user.ToMe();
    }
}

internal sealed class RemoveMyImageHandler(IdentityModuleDbContext db, ICurrentUser currentUser, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<RemoveMyImageCommand, MeResponse>
{
    public async Task<Result<MeResponse>> HandleAsync(RemoveMyImageCommand command, CancellationToken ct = default)
    {
        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.Id == currentUser.UserId, ct);
        if (user is null)
        {
            return IdentityErrors.UserNotFound;
        }

        if (user.ProfileImageKey is { } key)
        {
            user.SetProfileImage(null);
            await db.SaveChangesAsync(ct);
            afterCommit.Add(() => files.DeleteAsync(key, CancellationToken.None));
        }

        return user.ToMe();
    }
}

internal sealed class GetMyImageHandler(IdentityModuleDbContext db, ICurrentUser currentUser, IFileStorage files)
    : IQueryHandler<GetMyImageQuery, ProfileImage>
{
    public async Task<Result<ProfileImage>> HandleAsync(GetMyImageQuery query, CancellationToken ct = default)
    {
        string? key = await db.Users.Where(u => u.Id == currentUser.UserId).Select(u => u.ProfileImageKey).SingleOrDefaultAsync(ct);
        if (key is null || await files.OpenReadAsync(key, ct) is not { } file)
        {
            return IdentityErrors.ImageNotFound;
        }

        return new ProfileImage(file.Content, file.ContentType);
    }
}

internal sealed class ListMySessionsHandler(IdentityModuleDbContext db, ICurrentUser currentUser, TimeProvider clock)
    : IQueryHandler<ListMySessionsQuery, IReadOnlyList<SessionItem>>
{
    public async Task<Result<IReadOnlyList<SessionItem>>> HandleAsync(ListMySessionsQuery query, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return IdentityErrors.UserNotFound;
        }

        IReadOnlyList<SessionItem> sessions =
            await SessionQueries.LiveSessionsAsync(db, userId, currentUser.SessionId, clock.GetUtcNow(), ct);
        return Result.Success(sessions);
    }
}

internal sealed class RevokeMySessionHandler(IdentityModuleDbContext db, ICurrentUser currentUser, SessionRevoker sessions)
    : ICommandHandler<RevokeMySessionCommand>
{
    public async Task<Result> HandleAsync(RevokeMySessionCommand command, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId
            || !await sessions.RevokeOneAsync(userId, command.SessionId, userId, SessionRevokeReason.ByUser, ct))
        {
            return IdentityErrors.SessionNotFound;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
