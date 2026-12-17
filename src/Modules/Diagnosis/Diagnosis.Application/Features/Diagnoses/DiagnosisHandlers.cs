using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using Diagnosis.Application.Features.Categories;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Definitions;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Diagnoses;

/// <summary>Maps diagnoses and checks their category (Diagnosis v2 step 1).</summary>
internal sealed class DiagnosisReads(DiagnosisDbContext db)
{
    public async Task<DiagnosisDetails> DetailsAsync(Guid id, CancellationToken ct)
    {
        DiagnosisDefinition d = await db.Diagnoses.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        Dictionary<Guid, DiagnosisCategory> byId = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        return new DiagnosisDetails(
            d.Id, d.Code, d.CategoryId, Path(d.CategoryId, byId), d.NameAr, d.NameEn, d.ShortNameAr, d.ShortNameEn, d.Abbreviation, d.Nature.ToString(),
            d.DescriptionAr, d.DescriptionEn, d.Sequence, d.Status.ToString(), d.ActivatedAt, d.ActivatedBy,
            [.. d.Classifications.OrderBy(c => c.Sequence).Select(ToDto)], d.CreatedAt, d.CreatedBy, d.UpdatedAt, d.UpdatedBy, d.Version);
    }

    public static ClassificationDto ToDto(DiagnosisClassification c) =>
        new(c.Id, c.Code, c.System.ToString(), c.SystemOther, c.StandardCode, c.Version, c.OfficialName, c.ReferenceUrl, c.Notes);

    /// <summary>The categories from the top down to <paramref name="categoryId"/>.</summary>
    public static IReadOnlyList<CategoryPathItem> Path(Guid categoryId, IReadOnlyDictionary<Guid, DiagnosisCategory> byId)
    {
        List<CategoryPathItem> path = [];
        Guid? id = categoryId;
        for (int guard = 0; id is { } current && guard < 10 && byId.TryGetValue(current, out DiagnosisCategory? c); guard++)
        {
            path.Insert(0, new CategoryPathItem(c.Id, c.Code, c.NameAr, c.NameEn, c.Level));
            id = c.ParentId;
        }

        return path;
    }

    public async Task<int> NextSequenceAsync(Guid categoryId, CancellationToken ct) =>
        (await db.Diagnoses.Where(d => d.CategoryId == categoryId).MaxAsync(d => (int?)d.Sequence, ct) ?? 0) + 1;

    public Task<bool> NameTakenAsync(Guid? self, string nameAr, string nameEn, CancellationToken ct)
    {
        string ar = nameAr.Trim();
        string en = nameEn.Trim();
        return db.Diagnoses.AnyAsync(d => d.Id != self && (d.NameAr == ar || d.NameEn == en), ct);
    }

    public static DiagnosisText Text(string nameAr, string nameEn, string? shortAr, string? shortEn, string? abbreviation, string nature, string? dAr,
        string? dEn) =>
        new(nameAr, nameEn, shortAr, shortEn, abbreviation, Enum.Parse<DiagnosisNature>(nature), dAr, dEn);

    public static List<ClassificationInput> Inputs(IReadOnlyList<ClassificationDto>? dtos) =>
    [
        .. (dtos ?? []).Select(c => new ClassificationInput(
            c.Id, Enum.Parse<ClassificationSystem>(c.System), c.SystemOther, c.StandardCode, c.Version, c.OfficialName, c.ReferenceUrl, c.Notes)),
    ];

    /// <summary>Applies the classifications, taking a system code from the sequence for each new row.</summary>
    public async Task<Result> SetClassificationsAsync(DiagnosisDefinition diagnosis, IReadOnlyList<ClassificationDto>? dtos, CancellationToken ct)
    {
        List<ClassificationInput> inputs = Inputs(dtos);
        Queue<string> codes = new();
        for (int i = inputs.Count(c => c.Id is null); i > 0; i--)
        {
            codes.Enqueue(await db.NextClassificationCodeAsync(ct));
        }

        return diagnosis.SetClassifications(inputs, codes.Dequeue);
    }
}

/// <summary>The checks shared by create and update (field errors, 400 <c>validation.failed</c>).</summary>
internal static class DiagnosisRules
{
    public static void Text<T>(AbstractValidator<T> v, Func<T, string?> nameAr, Func<T, string?> nameEn, Func<T, string?> shortAr, Func<T, string?> shortEn,
        Func<T, string?> abbreviation, Func<T, string?> nature, Func<T, string?> dAr, Func<T, string?> dEn, Func<T, Guid> categoryId,
        Func<T, IReadOnlyList<ClassificationDto>?> classifications)
    {
        v.RuleFor(c => nameAr(c)).NotEmpty().MaximumLength(DiagnosisDefinition.NameMaxLength).OverridePropertyName("nameAr");
        v.RuleFor(c => nameEn(c)).NotEmpty().MaximumLength(DiagnosisDefinition.NameMaxLength).OverridePropertyName("nameEn");
        v.RuleFor(c => shortAr(c)).MaximumLength(DiagnosisDefinition.ShortNameMaxLength).OverridePropertyName("shortNameAr");
        v.RuleFor(c => shortEn(c)).MaximumLength(DiagnosisDefinition.ShortNameMaxLength).OverridePropertyName("shortNameEn");
        v.RuleFor(c => abbreviation(c)).MaximumLength(DiagnosisDefinition.AbbreviationMaxLength).OverridePropertyName("abbreviation");
        v.RuleFor(c => nature(c)).Must(n => n is not null && DiagnosisDefinitions.Natures.Contains(n))
            .WithErrorCode("diagnosis.diagnoses.nature_invalid").WithMessage("Choose Clinical or SchoolConcern.").OverridePropertyName("nature");
        v.RuleFor(c => dAr(c)).MaximumLength(DiagnosisDefinition.DescriptionMaxLength).OverridePropertyName("descriptionAr");
        v.RuleFor(c => dEn(c)).MaximumLength(DiagnosisDefinition.DescriptionMaxLength).OverridePropertyName("descriptionEn");
        v.RuleFor(c => categoryId(c)).NotEmpty().OverridePropertyName("categoryId");
        v.RuleForEach(c => classifications(c) ?? Array.Empty<ClassificationDto>()).SetValidator(new ClassificationValidator())
            .OverridePropertyName("classifications");
    }
}

internal sealed class ClassificationValidator : AbstractValidator<ClassificationDto>
{
    public ClassificationValidator()
    {
        RuleFor(c => c.System).Must(s => s is not null && DiagnosisDefinitions.ClassificationSystems.Contains(s))
            .WithErrorCode("diagnosis.classifications.system_invalid").WithMessage("Choose ICD10, ICD11, DSM5TR or Other.");
        RuleFor(c => c.SystemOther).NotEmpty().When(c => c.System == "Other")
            .WithErrorCode("diagnosis.classifications.system_other_required").WithMessage("Name the other system.");
        RuleFor(c => c.SystemOther).MaximumLength(DiagnosisClassification.SystemOtherMaxLength);
        RuleFor(c => c.StandardCode).NotEmpty().WithErrorCode("diagnosis.classifications.standard_code_required").WithMessage("Give the code of the reference.");
        RuleFor(c => c.StandardCode).MaximumLength(DiagnosisClassification.StandardCodeMaxLength);
        RuleFor(c => c.Version).MaximumLength(DiagnosisClassification.VersionMaxLength);
        RuleFor(c => c.OfficialName).NotEmpty().WithErrorCode("diagnosis.classifications.official_name_required")
            .WithMessage("Give the official name as the reference writes it.");
        RuleFor(c => c.OfficialName).MaximumLength(DiagnosisClassification.OfficialNameMaxLength);
        RuleFor(c => c.ReferenceUrl).MaximumLength(DiagnosisClassification.ReferenceUrlMaxLength)
            .Must(u => Uri.TryCreate(u, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps)
            .When(c => !string.IsNullOrWhiteSpace(c.ReferenceUrl))
            .WithErrorCode("diagnosis.classifications.url_invalid").WithMessage("The reference link must start with https://.");
        RuleFor(c => c.Notes).MaximumLength(DiagnosisClassification.NotesMaxLength);
    }
}

internal sealed class CreateDiagnosisValidator : AbstractValidator<CreateDiagnosisCommand>
{
    public CreateDiagnosisValidator()
    {
        RuleFor(c => c.Code).NotEmpty().Must(code => CategoryReads.CodePattern().IsMatch(DiagnosisDefinition.NormalizeCode(code ?? string.Empty)))
            .WithErrorCode("diagnosis.diagnoses.code_invalid").WithMessage("Use 1 to 30 letters, digits or dashes.");
        DiagnosisRules.Text(this, c => c.NameAr, c => c.NameEn, c => c.ShortNameAr, c => c.ShortNameEn, c => c.Abbreviation, c => c.Nature, c => c.DescriptionAr,
            c => c.DescriptionEn, c => c.CategoryId, c => c.Classifications);
    }
}

internal sealed class UpdateDiagnosisValidator : AbstractValidator<UpdateDiagnosisCommand>
{
    public UpdateDiagnosisValidator() =>
        DiagnosisRules.Text(this, c => c.NameAr, c => c.NameEn, c => c.ShortNameAr, c => c.ShortNameEn, c => c.Abbreviation, c => c.Nature, c => c.DescriptionAr,
            c => c.DescriptionEn, c => c.CategoryId, c => c.Classifications);
}

internal sealed class ListDiagnosesHandler(DiagnosisDbContext db) : IQueryHandler<ListDiagnosesQuery, PageResponse<DiagnosisListItem>>
{
    public async Task<Result<PageResponse<DiagnosisListItem>>> HandleAsync(ListDiagnosesQuery query, CancellationToken ct = default)
    {
        List<DiagnosisCategory> categories = await db.Categories.AsNoTracking().ToListAsync(ct);
        var byId = categories.ToDictionary(c => c.Id);
        IQueryable<DiagnosisDefinition> rows = db.Diagnoses.AsNoTracking();
        if (Like.Contains(query.Search) is { } pattern)
        {
            rows = rows.Where(d => EF.Functions.ILike(d.Code, pattern, Like.EscapeCharacter) || EF.Functions.ILike(d.NameAr, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(d.NameEn, pattern, Like.EscapeCharacter) || d.Abbreviation != null && EF.Functions.ILike(d.Abbreviation, pattern, Like.EscapeCharacter)
                || d.Classifications.Any(c => EF.Functions.ILike(c.StandardCode, pattern, Like.EscapeCharacter)));
        }

        if (query.CategoryId is { } categoryId)
        {
            Guid[] scope = [categoryId, .. CategoryReads.Descendants(categoryId, categories).Keys];
            rows = rows.Where(d => scope.Contains(d.CategoryId));
        }

        if (!string.IsNullOrWhiteSpace(query.Status) && Enum.TryParse(query.Status, out DiagnosisStatus status))
        {
            rows = rows.Where(d => d.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Nature) && Enum.TryParse(query.Nature, out DiagnosisNature nature))
        {
            rows = rows.Where(d => d.Nature == nature);
        }

        rows = (query.Sort ?? "sequence") switch
        {
            "name" => rows.OrderBy(d => d.NameEn),
            "-name" => rows.OrderByDescending(d => d.NameEn),
            "code" => rows.OrderBy(d => d.Code),
            "-code" => rows.OrderByDescending(d => d.Code),
            "updated" => rows.OrderBy(d => d.UpdatedAt ?? d.CreatedAt),
            "-updated" => rows.OrderByDescending(d => d.UpdatedAt ?? d.CreatedAt),
            _ => rows.OrderBy(d => d.CategoryId).ThenBy(d => d.Sequence).ThenBy(d => d.Code),
        };

        (int page, int pageSize) = PageResponse<DiagnosisListItem>.Normalize(query.Page, query.PageSize);
        int total = await rows.CountAsync(ct);
        if (!PageWindow.TrySkip(page, pageSize, out int skip))
        {
            return PageResponse<DiagnosisListItem>.Empty(page, pageSize, total);
        }

        List<DiagnosisDefinition> items = await rows.Skip(skip).Take(pageSize).ToListAsync(ct);
        return new PageResponse<DiagnosisListItem>(
            [
                .. items.Select(d => new DiagnosisListItem(
                    d.Id, d.Code, d.NameAr, d.NameEn, d.Abbreviation, d.Nature.ToString(), d.Status.ToString(), d.CategoryId, byId[d.CategoryId].NameAr,
                    byId[d.CategoryId].NameEn, [.. d.Classifications.OrderBy(c => c.Sequence).Select(c => c.StandardCode).Distinct()], d.Sequence,
                    d.UpdatedAt ?? d.CreatedAt)),
            ],
            page, pageSize, total);
    }
}

internal sealed class LookupDiagnosesHandler(DiagnosisDbContext db) : IQueryHandler<LookupDiagnosesQuery, IReadOnlyList<DiagnosisLookupItem>>
{
    public const int MaxLimit = 200;

    public async Task<Result<IReadOnlyList<DiagnosisLookupItem>>> HandleAsync(LookupDiagnosesQuery query, CancellationToken ct = default)
    {
        List<DiagnosisCategory> categories = await db.Categories.AsNoTracking().ToListAsync(ct);
        var byId = categories.ToDictionary(c => c.Id);
        IQueryable<DiagnosisDefinition> rows = db.Diagnoses.AsNoTracking().IgnoreAutoIncludes();
        int limit = Math.Clamp(query.Limit, 1, MaxLimit);
        if (query.Ids is { Count: > 0 })
        {
            // Resolving chosen ids shows them whatever their status (a picker shows what is already saved).
            Guid[] wanted = [.. query.Ids.Distinct().Take(MaxLimit)];
            rows = rows.Where(d => wanted.Contains(d.Id));
        }
        else if (!query.IncludeInactive)
        {
            rows = rows.Where(d => d.Status == DiagnosisStatus.Active);
        }

        if (Like.Contains(query.Search) is { } pattern)
        {
            rows = rows.Where(d => EF.Functions.ILike(d.Code, pattern, Like.EscapeCharacter) || EF.Functions.ILike(d.NameAr, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(d.NameEn, pattern, Like.EscapeCharacter) || d.Abbreviation != null && EF.Functions.ILike(d.Abbreviation, pattern, Like.EscapeCharacter));
        }

        if (query.CategoryId is { } categoryId)
        {
            Guid[] scope = [categoryId, .. CategoryReads.Descendants(categoryId, categories).Keys];
            rows = rows.Where(d => scope.Contains(d.CategoryId));
        }

        List<DiagnosisDefinition> items = await rows.OrderBy(d => d.NameEn).Take(limit).ToListAsync(ct);
        return items.Select(d => new DiagnosisLookupItem(
            d.Id, d.Code, d.NameAr, d.NameEn, d.Abbreviation, d.Status.ToString(), d.CategoryId, byId[d.CategoryId].NameAr, byId[d.CategoryId].NameEn)).ToList();
    }
}

internal sealed class GetDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads) : IQueryHandler<GetDiagnosisQuery, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(GetDiagnosisQuery query, CancellationToken ct = default) =>
        await db.Diagnoses.AnyAsync(d => d.Id == query.Id, ct) ? await reads.DetailsAsync(query.Id, ct) : DiagnosisErrors.DiagnosisNotFound;
}

internal sealed class GetDiagnosisUsageHandler(DiagnosisDbContext db, DefinitionUsage usage) : IQueryHandler<GetDiagnosisUsageQuery, IReadOnlyList<UsageItem>>
{
    public async Task<Result<IReadOnlyList<UsageItem>>> HandleAsync(GetDiagnosisUsageQuery query, CancellationToken ct = default) =>
        await db.Diagnoses.AnyAsync(d => d.Id == query.Id, ct)
            ? Result.Success(await usage.OfDiagnosisAsync(query.Id, ct))
            : DiagnosisErrors.DiagnosisNotFound;
}

internal sealed class CreateDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateDiagnosisCommand, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(CreateDiagnosisCommand command, CancellationToken ct = default)
    {
        string code = DiagnosisDefinition.NormalizeCode(command.Code);
        if (await db.Diagnoses.AnyAsync(d => d.Code == code, ct))
        {
            return DiagnosisErrors.DiagnosisCodeTaken;
        }

        if (await db.Categories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == command.CategoryId, ct) is not { } category)
        {
            return DiagnosisErrors.DiagnosisCategoryNotFound;
        }

        if (!category.IsActive)
        {
            return DiagnosisErrors.DiagnosisCategoryInactive;
        }

        if (await reads.NameTakenAsync(null, command.NameAr, command.NameEn, ct))
        {
            return DiagnosisErrors.DiagnosisNameTaken;
        }

        var diagnosis = DiagnosisDefinition.Create(
            null, code, category.Id,
            DiagnosisReads.Text(command.NameAr, command.NameEn, command.ShortNameAr, command.ShortNameEn, command.Abbreviation, command.Nature,
                command.DescriptionAr, command.DescriptionEn),
            await reads.NextSequenceAsync(category.Id, ct), clock.GetUtcNow(), user.UserId);
        Result classified = await reads.SetClassificationsAsync(diagnosis, command.Classifications, ct);
        if (classified.IsFailure)
        {
            return classified.Error;
        }

        db.Diagnoses.Add(diagnosis);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(diagnosis.Id, ct);
    }
}

internal sealed class UpdateDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<UpdateDiagnosisCommand, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(UpdateDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await db.Diagnoses.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        if (command.ExpectedVersion is { } v && v != diagnosis.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        int sequence = diagnosis.Sequence;
        if (command.CategoryId != diagnosis.CategoryId)
        {
            if (await db.Categories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == command.CategoryId, ct) is not { } category)
            {
                return DiagnosisErrors.DiagnosisCategoryNotFound;
            }

            if (!category.IsActive)
            {
                return DiagnosisErrors.DiagnosisCategoryInactive;
            }

            sequence = await reads.NextSequenceAsync(category.Id, ct);
        }

        if (await reads.NameTakenAsync(diagnosis.Id, command.NameAr, command.NameEn, ct))
        {
            return DiagnosisErrors.DiagnosisNameTaken;
        }

        Result classified = await reads.SetClassificationsAsync(diagnosis, command.Classifications, ct);
        if (classified.IsFailure)
        {
            return classified.Error;
        }

        diagnosis.Update(
            command.CategoryId, sequence,
            DiagnosisReads.Text(command.NameAr, command.NameEn, command.ShortNameAr, command.ShortNameEn, command.Abbreviation, command.Nature,
                command.DescriptionAr, command.DescriptionEn),
            clock.GetUtcNow(), user.UserId);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(diagnosis.Id, ct);
    }
}

internal sealed class ActivateDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<ActivateDiagnosisCommand, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(ActivateDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await db.Diagnoses.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        if (command.ExpectedVersion is { } v && v != diagnosis.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        Dictionary<Guid, DiagnosisCategory> byId = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        Result activated = diagnosis.Activate(CategoryReads.EffectivelyActive(diagnosis.CategoryId, byId), clock.GetUtcNow(), user.UserId);
        if (activated.IsFailure)
        {
            return activated.Error;
        }

        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(diagnosis.Id, ct);
    }
}

internal sealed class DeactivateDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<DeactivateDiagnosisCommand, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(DeactivateDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await db.Diagnoses.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        if (command.ExpectedVersion is { } v && v != diagnosis.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        Result deactivated = diagnosis.Deactivate(clock.GetUtcNow(), user.UserId);
        if (deactivated.IsFailure)
        {
            return deactivated.Error;
        }

        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(diagnosis.Id, ct);
    }
}

internal sealed class ReorderDiagnosesHandler(DiagnosisDbContext db) : ICommandHandler<ReorderDiagnosesCommand>
{
    public async Task<Result> HandleAsync(ReorderDiagnosesCommand command, CancellationToken ct = default)
    {
        List<DiagnosisDefinition> rows = await db.Diagnoses.IgnoreAutoIncludes().Where(d => d.CategoryId == command.CategoryId).ToListAsync(ct);
        if (rows.Count != command.Ids.Count || command.Ids.Distinct().Count() != command.Ids.Count || rows.Any(r => !command.Ids.Contains(r.Id)))
        {
            return DiagnosisErrors.DiagnosisOrderInvalid;
        }

        for (int i = 0; i < command.Ids.Count; i++)
        {
            rows.Single(r => r.Id == command.Ids[i]).SetSequence(i + 1);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class DeleteDiagnosisHandler(DiagnosisDbContext db, DefinitionUsage usage) : ICommandHandler<DeleteDiagnosisCommand>
{
    public async Task<Result> HandleAsync(DeleteDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await db.Diagnoses.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        IReadOnlyList<UsageItem> used = await usage.OfDiagnosisAsync(diagnosis.Id, ct);
        if (used.Count > 0)
        {
            return DiagnosisErrors.DiagnosisInUse.WithExtension("usage", used);
        }

        db.Diagnoses.Remove(diagnosis);
        await db.SaveChangesAsync(ct);
        int sequence = 1;
        foreach (DiagnosisDefinition sibling in await db.Diagnoses.IgnoreAutoIncludes().Where(d => d.CategoryId == diagnosis.CategoryId).OrderBy(d => d.Sequence)
                     .ToListAsync(ct))
        {
            sibling.SetSequence(sequence++);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
