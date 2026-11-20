using BuildingBlocks.Behaviors;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Organization.Application.Features.Files;
using Organization.Contracts.Companies;
using Organization.Domain;
using Organization.Domain.Companies;
using Organization.Infrastructure.Persistence;
using SharedKernel;

namespace Organization.Application.Features.Companies;

internal static class CompanyMapping
{
    public static CompanyDetails ToDetails(this Company c) => new(
        c.Id, c.Code, c.NameAr, c.NameEn, c.Email, c.PhoneNumber, c.Address, LogoRules.VersionOf(c.LogoKey), c.IsActive,
        c.CreatedAt, c.Version);

    /// <summary>The caller's company (release 1 has one). Anonymous callers have none.</summary>
    public static Task<Company?> CallersAsync(this OrganizationDbContext db, IScopeContext scope, CancellationToken ct) =>
        scope.CompanyId == Guid.Empty
            ? Task.FromResult<Company?>(null)
            : db.Companies.SingleOrDefaultAsync(c => c.Id == scope.CompanyId, ct);

    /// <summary>The single company of release 1, for anonymous reads.</summary>
    public static IQueryable<Company> Default(this OrganizationDbContext db) =>
        db.Companies.AsNoTracking().OrderBy(c => c.CreatedAt).Take(1);
}

internal sealed class GetPublicCompanyHandler(OrganizationDbContext db) : IQueryHandler<GetPublicCompanyQuery, PublicCompany>
{
    public async Task<Result<PublicCompany>> HandleAsync(GetPublicCompanyQuery query, CancellationToken ct = default)
    {
        var company = await db.Default().Select(c => new { c.Code, c.NameAr, c.NameEn, c.LogoKey }).SingleOrDefaultAsync(ct);
        return company is null
            ? OrganizationErrors.CompanyNotFound
            : new PublicCompany(company.Code, company.NameAr, company.NameEn, LogoRules.VersionOf(company.LogoKey));
    }
}

internal sealed class GetCompanyLogoHandler(OrganizationDbContext db, IFileStorage files) : IQueryHandler<GetCompanyLogoQuery, LogoFile>
{
    public async Task<Result<LogoFile>> HandleAsync(GetCompanyLogoQuery query, CancellationToken ct = default)
    {
        string? key = await db.Default().Select(c => c.LogoKey).SingleOrDefaultAsync(ct);
        if (key is null || await files.OpenReadAsync(key, ct) is not { } file)
        {
            return OrganizationErrors.LogoNotFound;
        }

        return new LogoFile(file.Content, file.ContentType, LogoRules.VersionOf(key)!);
    }
}

internal sealed class GetCompanyHandler(OrganizationDbContext db, IScopeContext scope) : IQueryHandler<GetCompanyQuery, CompanyDetails>
{
    public async Task<Result<CompanyDetails>> HandleAsync(GetCompanyQuery query, CancellationToken ct = default) =>
        await db.CallersAsync(scope, ct) is { } company ? company.ToDetails() : OrganizationErrors.CompanyNotFound;
}

internal sealed class UpdateCompanyHandler(OrganizationDbContext db, IScopeContext scope) : ICommandHandler<UpdateCompanyCommand, CompanyDetails>
{
    public async Task<Result<CompanyDetails>> HandleAsync(UpdateCompanyCommand command, CancellationToken ct = default)
    {
        if (await db.CallersAsync(scope, ct) is not { } company)
        {
            return OrganizationErrors.CompanyNotFound;
        }

        if (command.ExpectedVersion is { } expected && expected != company.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        company.Update(command.NameAr, command.NameEn, command.Email, command.PhoneNumber, command.Address);
        await db.SaveChangesAsync(ct);
        return company.ToDetails();
    }
}

internal sealed class UpdateCompanyValidator : AbstractValidator<UpdateCompanyCommand>
{
    public UpdateCompanyValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(Company.NameMaxLength);
        RuleFor(c => c.NameEn).NotEmpty().MaximumLength(Company.NameMaxLength);
        RuleFor(c => c.Email).EmailAddress().MaximumLength(256).When(c => !string.IsNullOrWhiteSpace(c.Email));
        RuleFor(c => c.PhoneNumber).MaximumLength(32);
        RuleFor(c => c.Address).MaximumLength(500);
    }
}

/// <summary>Stores the new logo first and deletes the old file only after the change commits, so a failure
/// never leaves the company pointing at a missing file.</summary>
internal sealed class SetCompanyLogoHandler(OrganizationDbContext db, IScopeContext scope, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<SetCompanyLogoCommand, CompanyDetails>
{
    public async Task<Result<CompanyDetails>> HandleAsync(SetCompanyLogoCommand command, CancellationToken ct = default)
    {
        Result<string> type = LogoRules.Check(command.Content);
        if (type.IsFailure)
        {
            return type.Error;
        }

        if (await db.CallersAsync(scope, ct) is not { } company)
        {
            return OrganizationErrors.CompanyNotFound;
        }

        string? previous = company.LogoKey;
        using MemoryStream content = new(command.Content, writable: false);
        string key = await files.SaveAsync(content, type.Value!, ct);
        company.SetLogo(key);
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

        return company.ToDetails();
    }
}

internal sealed class RemoveCompanyLogoHandler(OrganizationDbContext db, IScopeContext scope, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<RemoveCompanyLogoCommand, CompanyDetails>
{
    public async Task<Result<CompanyDetails>> HandleAsync(RemoveCompanyLogoCommand command, CancellationToken ct = default)
    {
        if (await db.CallersAsync(scope, ct) is not { } company)
        {
            return OrganizationErrors.CompanyNotFound;
        }

        if (company.LogoKey is { } key)
        {
            company.SetLogo(null);
            await db.SaveChangesAsync(ct);
            afterCommit.Add(() => files.DeleteAsync(key, CancellationToken.None));
        }

        return company.ToDetails();
    }
}

internal sealed class SetCompanyStatusHandler(OrganizationDbContext db, IScopeContext scope) : ICommandHandler<SetCompanyStatusCommand, CompanyDetails>
{
    public async Task<Result<CompanyDetails>> HandleAsync(SetCompanyStatusCommand command, CancellationToken ct = default)
    {
        if (await db.CallersAsync(scope, ct) is not { } company)
        {
            return OrganizationErrors.CompanyNotFound;
        }

        company.SetActive(command.IsActive);
        await db.SaveChangesAsync(ct);
        return company.ToDetails();
    }
}
