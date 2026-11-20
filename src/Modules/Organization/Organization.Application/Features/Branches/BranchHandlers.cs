using BuildingBlocks;
using BuildingBlocks.Behaviors;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Scope;
using FluentValidation;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Organization.Application.Features.Files;
using Organization.Contracts.Branches;
using Organization.Contracts.Companies;
using Organization.Domain;
using Organization.Domain.Branches;
using Organization.Domain.Companies;
using Organization.Infrastructure.Persistence;
using SharedKernel;

namespace Organization.Application.Features.Branches;

internal static class BranchMapping
{
    public static async Task<BranchDetails> ToDetailsAsync(this Branch b, IUserDirectory users, CancellationToken ct)
    {
        BranchManager? manager = null;
        if (b.ManagerUserId is { } managerId && await users.GetAsync(managerId, ct) is { } user)
        {
            manager = new BranchManager(user.Id, user.FullName, user.Email, user.IsActive,
                await users.HoldsBranchManagerRoleAsync(user.Id, b.Id, ct));
        }

        return new BranchDetails(
            b.Id, b.Code, b.NameAr, b.NameEn, b.City, b.Email, b.PhoneNumber, b.Address, LogoRules.VersionOf(b.LogoKey),
            b.IsActive, b.DeactivatedAt, manager, b.CreatedAt, b.Version);
    }

    /// <summary>The branch in the caller's company. The scope decorator has already checked access.</summary>
    public static Task<Branch?> FindAsync(this OrganizationDbContext db, IScopeContext scope, Guid branchId, CancellationToken ct) =>
        db.Branches.SingleOrDefaultAsync(b => b.Id == branchId && b.CompanyId == scope.CompanyId, ct);
}

internal sealed class GetBranchHandler(OrganizationDbContext db, IScopeContext scope, IUserDirectory users)
    : IQueryHandler<GetBranchQuery, BranchDetails>
{
    public async Task<Result<BranchDetails>> HandleAsync(GetBranchQuery query, CancellationToken ct = default) =>
        await db.FindAsync(scope, query.BranchId, ct) is { } branch
            ? await branch.ToDetailsAsync(users, ct)
            : OrganizationErrors.BranchNotFound;
}

internal sealed class CreateBranchHandler(OrganizationDbContext db, IScopeContext scope, IUserDirectory users, TimeProvider clock)
    : ICommandHandler<CreateBranchCommand, BranchDetails>
{
    public async Task<Result<BranchDetails>> HandleAsync(CreateBranchCommand command, CancellationToken ct = default)
    {
        if (!await db.Companies.AnyAsync(c => c.Id == scope.CompanyId, ct))
        {
            return OrganizationErrors.CompanyNotFound;
        }

        string code = Branch.NormalizeCode(command.Code);
        if (await db.Branches.AnyAsync(b => b.Code == code, ct))
        {
            return OrganizationErrors.BranchCodeTaken;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var branch = Branch.Create(scope.CompanyId, code, command.NameAr, command.NameEn, command.City, now);
        branch.Update(command.NameAr, command.NameEn, command.City, command.Email, command.PhoneNumber, command.Address);
        db.Branches.Add(branch);
        db.Outbox().Enqueue(new BranchCreated(Guid.CreateVersion7(), now, branch.Id, branch.CompanyId));
        await db.SaveChangesAsync(ct);
        return await branch.ToDetailsAsync(users, ct);
    }
}

internal sealed class UpdateBranchHandler(OrganizationDbContext db, IScopeContext scope, IUserDirectory users)
    : ICommandHandler<UpdateBranchCommand, BranchDetails>
{
    public async Task<Result<BranchDetails>> HandleAsync(UpdateBranchCommand command, CancellationToken ct = default)
    {
        if (await db.FindAsync(scope, command.BranchId, ct) is not { } branch)
        {
            return OrganizationErrors.BranchNotFound;
        }

        if (command.ExpectedVersion is { } expected && expected != branch.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        branch.Update(command.NameAr, command.NameEn, command.City, command.Email, command.PhoneNumber, command.Address);
        await db.SaveChangesAsync(ct);
        return await branch.ToDetailsAsync(users, ct);
    }
}

internal sealed class CreateBranchValidator : AbstractValidator<CreateBranchCommand>
{
    public CreateBranchValidator()
    {
        RuleFor(c => c.Code).NotEmpty().Must(Branch.IsValidCode).WithErrorCode("organization.branches.code_invalid");
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(Branch.NameMaxLength);
        RuleFor(c => c.NameEn).NotEmpty().MaximumLength(Branch.NameMaxLength);
        RuleFor(c => c.City).NotEmpty().MaximumLength(Branch.CityMaxLength);
        RuleFor(c => c.Email).EmailAddress().MaximumLength(256).When(c => !string.IsNullOrWhiteSpace(c.Email));
        RuleFor(c => c.PhoneNumber).MaximumLength(32);
        RuleFor(c => c.Address).MaximumLength(500);
    }
}

internal sealed class UpdateBranchValidator : AbstractValidator<UpdateBranchCommand>
{
    public UpdateBranchValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(Branch.NameMaxLength);
        RuleFor(c => c.NameEn).NotEmpty().MaximumLength(Branch.NameMaxLength);
        RuleFor(c => c.City).NotEmpty().MaximumLength(Branch.CityMaxLength);
        RuleFor(c => c.Email).EmailAddress().MaximumLength(256).When(c => !string.IsNullOrWhiteSpace(c.Email));
        RuleFor(c => c.PhoneNumber).MaximumLength(32);
        RuleFor(c => c.Address).MaximumLength(500);
    }
}

/// <summary>As the company logo: the old file goes only after the new key has committed.</summary>
internal sealed class SetBranchLogoHandler(
    OrganizationDbContext db, IScopeContext scope, IUserDirectory users, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<SetBranchLogoCommand, BranchDetails>
{
    public async Task<Result<BranchDetails>> HandleAsync(SetBranchLogoCommand command, CancellationToken ct = default)
    {
        Result<string> type = LogoRules.Check(command.Content);
        if (type.IsFailure)
        {
            return type.Error;
        }

        if (await db.FindAsync(scope, command.BranchId, ct) is not { } branch)
        {
            return OrganizationErrors.BranchNotFound;
        }

        string? previous = branch.LogoKey;
        using MemoryStream content = new(command.Content, writable: false);
        string key = await files.SaveAsync(content, type.Value!, ct);
        branch.SetLogo(key);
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

        return await branch.ToDetailsAsync(users, ct);
    }
}

internal sealed class RemoveBranchLogoHandler(
    OrganizationDbContext db, IScopeContext scope, IUserDirectory users, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<RemoveBranchLogoCommand, BranchDetails>
{
    public async Task<Result<BranchDetails>> HandleAsync(RemoveBranchLogoCommand command, CancellationToken ct = default)
    {
        if (await db.FindAsync(scope, command.BranchId, ct) is not { } branch)
        {
            return OrganizationErrors.BranchNotFound;
        }

        if (branch.LogoKey is { } key)
        {
            branch.SetLogo(null);
            await db.SaveChangesAsync(ct);
            afterCommit.Add(() => files.DeleteAsync(key, CancellationToken.None));
        }

        return await branch.ToDetailsAsync(users, ct);
    }
}

internal sealed class GetBranchLogoHandler(OrganizationDbContext db, IScopeContext scope, IFileStorage files)
    : IQueryHandler<GetBranchLogoQuery, LogoFile>
{
    public async Task<Result<LogoFile>> HandleAsync(GetBranchLogoQuery query, CancellationToken ct = default)
    {
        string? key = await db.Branches.AsNoTracking()
            .Where(b => b.Id == query.BranchId && b.CompanyId == scope.CompanyId)
            .Select(b => b.LogoKey).SingleOrDefaultAsync(ct);
        if (key is null || await files.OpenReadAsync(key, ct) is not { } file)
        {
            return OrganizationErrors.LogoNotFound;
        }

        return new LogoFile(file.Content, file.ContentType, LogoRules.VersionOf(key)!);
    }
}

/// <summary>Deactivation keeps everything (BR-008, BR-013); Identity reacts to the event by rebuilding access
/// and ending the sessions of users left with no branch (decision D4).</summary>
internal sealed class DeactivateBranchHandler(
    OrganizationDbContext db, IScopeContext scope, IUserDirectory users, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<DeactivateBranchCommand, BranchDetails>
{
    public async Task<Result<BranchDetails>> HandleAsync(DeactivateBranchCommand command, CancellationToken ct = default)
    {
        if (await db.FindAsync(scope, command.BranchId, ct) is not { } branch)
        {
            return OrganizationErrors.BranchNotFound;
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (branch.Deactivate(currentUser.UserId, now))
        {
            db.Outbox().Enqueue(new BranchDeactivated(Guid.CreateVersion7(), now, branch.Id, branch.CompanyId));
            await db.SaveChangesAsync(ct);
        }

        return await branch.ToDetailsAsync(users, ct);
    }
}

internal sealed class ActivateBranchHandler(OrganizationDbContext db, IScopeContext scope, IUserDirectory users, TimeProvider clock)
    : ICommandHandler<ActivateBranchCommand, BranchDetails>
{
    public async Task<Result<BranchDetails>> HandleAsync(ActivateBranchCommand command, CancellationToken ct = default)
    {
        if (await db.FindAsync(scope, command.BranchId, ct) is not { } branch)
        {
            return OrganizationErrors.BranchNotFound;
        }

        if (branch.Activate())
        {
            db.Outbox().Enqueue(new BranchActivated(Guid.CreateVersion7(), clock.GetUtcNow(), branch.Id, branch.CompanyId));
            await db.SaveChangesAsync(ct);
        }

        return await branch.ToDetailsAsync(users, ct);
    }
}
