using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Configuration.Contracts.Settings;
using Configuration.Domain.Settings;
using Configuration.Infrastructure.Persistence;
using Configuration.Infrastructure.Settings;
using FluentValidation;
using Identity.Contracts.Users;
using SharedKernel;

namespace Configuration.Application.Features.Settings;

internal sealed class GetGuardianPortalHandler(GuardianPortal portal, IUserDirectory users) : IQueryHandler<GetGuardianPortalQuery, GuardianPortalDetails>
{
    public async Task<Result<GuardianPortalDetails>> HandleAsync(GetGuardianPortalQuery query, CancellationToken ct = default) =>
        await DetailsAsync(await portal.CurrentAsync(ct), users, ct);

    public static async Task<GuardianPortalDetails> DetailsAsync(GuardianPortalChange? change, IUserDirectory users, CancellationToken ct)
    {
        UserSummary? by = change?.ChangedBy is { } userId ? await users.GetAsync(userId, ct) : null;
        return new GuardianPortalDetails(change is { IsClosed: true }, change?.NoteAr, change?.NoteEn, change?.ChangedAt, by?.FullName, by?.FullNameEn);
    }
}

internal sealed class CloseGuardianPortalValidator : AbstractValidator<CloseGuardianPortalCommand>
{
    public CloseGuardianPortalValidator()
    {
        RuleFor(c => c.NoteAr).MaximumLength(GuardianPortalChange.NoteMaxLength);
        RuleFor(c => c.NoteEn).MaximumLength(GuardianPortalChange.NoteMaxLength);
    }
}

internal sealed class ChangeGuardianPortalNoteValidator : AbstractValidator<ChangeGuardianPortalNoteCommand>
{
    public ChangeGuardianPortalNoteValidator()
    {
        RuleFor(c => c.NoteAr).MaximumLength(GuardianPortalChange.NoteMaxLength);
        RuleFor(c => c.NoteEn).MaximumLength(GuardianPortalChange.NoteMaxLength);
    }
}

/// <summary>One change after the other: of two at the same moment the second knows the first, and its row has the higher number.</summary>
internal sealed class ChangeGuardianPortalHandler(
    ConfigurationDbContext db, GuardianPortal portal, IUserDirectory users, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<CloseGuardianPortalCommand, GuardianPortalDetails>, ICommandHandler<ChangeGuardianPortalNoteCommand, GuardianPortalDetails>,
        ICommandHandler<OpenGuardianPortalCommand, GuardianPortalDetails>
{
    public Task<Result<GuardianPortalDetails>> HandleAsync(CloseGuardianPortalCommand command, CancellationToken ct = default) =>
        SaveAsync(current => GuardianPortalChange.Close(current, command.NoteAr, command.NoteEn, currentUser.UserId, clock.GetUtcNow()), ct);

    public Task<Result<GuardianPortalDetails>> HandleAsync(ChangeGuardianPortalNoteCommand command, CancellationToken ct = default) =>
        SaveAsync(current => GuardianPortalChange.ChangeNote(current, command.NoteAr, command.NoteEn, currentUser.UserId, clock.GetUtcNow()), ct);

    public Task<Result<GuardianPortalDetails>> HandleAsync(OpenGuardianPortalCommand command, CancellationToken ct = default) =>
        SaveAsync(_ => GuardianPortalChange.Open(currentUser.UserId, clock.GetUtcNow()), ct);

    private async Task<Result<GuardianPortalDetails>> SaveAsync(Func<GuardianPortalChange?, Result<GuardianPortalChange>> change, CancellationToken ct)
    {
        await db.Database.LockAsync("configuration.guardian_portal", Guid.Empty, ct);
        GuardianPortalChange? current = await portal.CurrentAsync(ct);
        Result<GuardianPortalChange> next = change(current);
        if (next.IsFailure)
        {
            return next.Error;
        }

        if (next.Value != current)
        {
            db.GuardianPortalChanges.Add(next.Value!);
            await db.SaveChangesAsync(ct);
        }

        return await GetGuardianPortalHandler.DetailsAsync(await portal.CurrentAsync(ct), users, ct);
    }
}

internal sealed class GetGuardianPortalNoticeHandler(GuardianPortal portal) : IQueryHandler<GetGuardianPortalNoticeQuery, GuardianPortalNotice>
{
    public async Task<Result<GuardianPortalNotice>> HandleAsync(GetGuardianPortalNoticeQuery query, CancellationToken ct = default) =>
        await portal.CurrentAsync(ct) is { IsClosed: true } closed ? new GuardianPortalNotice(true, closed.NoteAr, closed.NoteEn) : new GuardianPortalNotice(false, null, null);
}
