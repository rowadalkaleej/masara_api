using System.Text.RegularExpressions;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Diagnosis.Contracts.Definitions;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Definitions;

/// <summary>Maps and checks diagnosis definitions (plan A2). Children keep their ids when sent back with them (or with
/// the same code), so student records that point at a sub-type, level, field or option stay valid.</summary>
internal sealed partial class DiagnosisReads(DiagnosisDbContext db)
{
    public static readonly string[] CodeSystems = ["ICD10", "ICD11", "DSM5TR", "Other"];
    public static readonly string[] Sides = ["Ear", "Eye"];

    [GeneratedRegex("^[A-Z0-9_-]{2,30}$")]
    public static partial Regex CodePattern();

    public async Task<DiagnosisDetails> DetailsAsync(DiagnosisDefinition d, CancellationToken ct)
    {
        DiagnosisCategory category = await db.Categories.AsNoTracking().SingleAsync(c => c.Id == d.CategoryId, ct);
        int students = await db.StudentDiagnoses.Where(s => s.DiagnosisId == d.Id).Select(s => s.StudentId).Distinct().CountAsync(ct);
        return new DiagnosisDetails(
            d.Id, d.Code, d.NameAr, d.NameEn, d.CategoryId, category.NameAr, category.NameEn, d.DescriptionAr, d.DescriptionEn, d.IsFormal, d.IsComposite, d.IsActive,
            d.ReviewedAt, [.. d.Codes.Select(ToDto)],
            [.. d.Subtypes.Select(s => new SubtypeDto(s.Id, s.Code, s.NameAr, s.NameEn, s.Group, s.Multiple, s.IsActive))],
            [.. d.Scales.Select(ToDto)], [.. d.Fields.Select(ToDto)], students, d.Version);
    }

    public static CodeDto ToDto(DiagnosisCode c) => new(c.System, c.Code, c.SystemOther, c.LabelAr, c.LabelEn);

    public static SeverityScaleDto ToDto(SeverityScale s) =>
        new(s.Id, s.Code, s.NameAr, s.NameEn, s.MinValue, s.MaxValue, [.. s.Levels.Select(l => new LevelDto(l.Id, l.Code, l.NameAr, l.NameEn, l.From, l.To))],
            s.PerSide, s.Required, s.IsActive);

    public static ReportFieldDto ToDto(ReportField f) =>
        new(f.Id, f.Code, f.NameAr, f.NameEn, f.Kind.ToString(), f.Unit, f.Min, f.Max, f.PerSide, f.Required, f.IsActive,
            [.. f.Options.Select(o => new OptionDto(o.Id, o.Code, o.NameAr, o.NameEn, o.IsActive))]);

    /// <summary>Builds the children from the input, keeping ids of existing children; null when the input is invalid.</summary>
    public static (IReadOnlyList<DiagnosisCode>, IReadOnlyList<DiagnosisSubtype>, IReadOnlyList<SeverityScale>, IReadOnlyList<ReportField>)? Build(
        DiagnosisInput input, DiagnosisDefinition? existing)
    {
        if (string.IsNullOrWhiteSpace(input.NameAr) || string.IsNullOrWhiteSpace(input.NameEn) || input.NameAr.Length > 200 || input.NameEn.Length > 200)
        {
            return null;
        }

        List<DiagnosisCode> codes = [];
        foreach (CodeDto c in input.Codes ?? [])
        {
            if (!CodeSystems.Contains(c.System) || string.IsNullOrWhiteSpace(c.Code) || c.Code.Length > 30 || c.System == "Other" && string.IsNullOrWhiteSpace(c.SystemOther))
            {
                return null;
            }

            codes.Add(new DiagnosisCode(c.System, c.Code.Trim(), c.System == "Other" ? c.SystemOther?.Trim() : null, Clean(c.LabelAr), Clean(c.LabelEn)));
        }

        if (codes.GroupBy(c => (c.System, c.Code)).Any(g => g.Count() > 1))
        {
            return null;
        }

        List<DiagnosisSubtype> subtypes = [];
        foreach (SubtypeDto s in input.Subtypes ?? [])
        {
            if (!ValidChild(s.Code, s.NameAr, s.NameEn))
            {
                return null;
            }

            Guid id = KeepId(s.Id, s.Code, existing?.Subtypes.Select(x => (x.Id, x.Code)));
            subtypes.Add(new DiagnosisSubtype(id, Norm(s.Code), s.NameAr.Trim(), s.NameEn.Trim(), Clean(s.Group), s.Multiple, s.IsActive));
        }

        List<SeverityScale> scales = [];
        foreach (SeverityScaleDto s in input.Scales ?? [])
        {
            // Q3: a number range (0–1000), with optional bands inside it as hints.
            if (!ValidChild(s.Code, s.NameAr, s.NameEn) || s.MinValue < 0 || s.MaxValue > 1000 || s.MinValue >= s.MaxValue
                || s.PerSide is not null && !Sides.Contains(s.PerSide))
            {
                return null;
            }

            SeverityScale? old = existing?.Scales.FirstOrDefault(x => x.Id == s.Id || x.Code == Norm(s.Code));
            List<SeverityLevel> levels = [];
            foreach (LevelDto l in s.Levels ?? [])
            {
                if (!ValidChild(l.Code, l.NameAr, l.NameEn) || l.From > l.To || l.From < s.MinValue || l.To > s.MaxValue)
                {
                    return null;
                }

                levels.Add(new SeverityLevel(KeepId(l.Id, l.Code, old?.Levels.Select(x => (x.Id, x.Code))), Norm(l.Code), l.NameAr.Trim(), l.NameEn.Trim(), l.From, l.To));
            }

            List<SeverityLevel> byFrom = [.. levels.OrderBy(l => l.From)];
            if (levels.GroupBy(l => l.Code).Any(g => g.Count() > 1) || byFrom.Zip(byFrom.Skip(1)).Any(p => p.Second.From <= p.First.To))
            {
                return null;
            }

            scales.Add(new SeverityScale(old?.Id ?? Guid.CreateVersion7(), Norm(s.Code), s.NameAr.Trim(), s.NameEn.Trim(), s.MinValue, s.MaxValue, levels, s.PerSide,
                s.Required, s.IsActive));
        }

        List<ReportField> fields = [];
        foreach (ReportFieldDto f in input.Fields ?? [])
        {
            if (!ValidChild(f.Code, f.NameAr, f.NameEn) || !Enums.TryParse(f.Kind, out ReportFieldKind kind) || f.PerSide is not null && !Sides.Contains(f.PerSide)
                || f.Min is { } min && f.Max is { } max && min > max)
            {
                return null;
            }

            ReportField? old = existing?.Fields.FirstOrDefault(x => x.Id == f.Id || x.Code == Norm(f.Code));
            List<ReportFieldOption> options = [];
            foreach (OptionDto o in f.Options ?? [])
            {
                if (!ValidChild(o.Code, o.NameAr, o.NameEn))
                {
                    return null;
                }

                options.Add(new ReportFieldOption(KeepId(o.Id, o.Code, old?.Options.Select(x => (x.Id, x.Code))), Norm(o.Code), o.NameAr.Trim(), o.NameEn.Trim(), o.IsActive));
            }

            bool choice = kind is ReportFieldKind.Choice or ReportFieldKind.MultiChoice;
            if (choice != options.Count > 0 || options.GroupBy(o => o.Code).Any(g => g.Count() > 1))
            {
                return null;
            }

            fields.Add(new ReportField(old?.Id ?? Guid.CreateVersion7(), Norm(f.Code), f.NameAr.Trim(), f.NameEn.Trim(), kind, Clean(f.Unit),
                kind == ReportFieldKind.Number ? f.Min : null, kind == ReportFieldKind.Number ? f.Max : null, f.PerSide, f.Required, f.IsActive, options));
        }

        if (subtypes.GroupBy(s => s.Code).Any(g => g.Count() > 1) || scales.GroupBy(s => s.Code).Any(g => g.Count() > 1)
            || fields.GroupBy(f => f.Code).Any(g => g.Count() > 1))
        {
            return null;
        }

        return (codes, subtypes, scales, fields);
    }

    /// <summary>The ids of children that student records of this diagnosis use (the child tables' foreign keys refuse
    /// deleting them too).</summary>
    public async Task<HashSet<Guid>> UsedChildIdsAsync(Guid diagnosisId, CancellationToken ct)
    {
        IQueryable<Guid> records = db.StudentDiagnoses.Where(s => s.DiagnosisId == diagnosisId).Select(s => s.Id);
        return
        [
            .. await db.StudentSubtypes.Where(x => records.Contains(x.StudentDiagnosisId)).Select(x => x.SubtypeId).Distinct().ToListAsync(ct),
            .. await db.StudentSeverities.Where(x => records.Contains(x.StudentDiagnosisId)).Select(x => x.ScaleId).Distinct().ToListAsync(ct),
            .. await db.StudentFieldValues.Where(x => records.Contains(x.StudentDiagnosisId)).Select(x => x.FieldId).Distinct().ToListAsync(ct),
            .. await db.StudentFieldOptions.Where(x => db.StudentFieldValues.Any(v => v.Id == x.FieldValueId && records.Contains(v.StudentDiagnosisId)))
                .Select(x => x.OptionId).Distinct().ToListAsync(ct),
        ];
    }

    /// <summary>Q3: a scale used by students cannot shrink below the values they hold.</summary>
    public async Task<bool> RangesKeepValuesAsync(IReadOnlyList<SeverityScale> scales, CancellationToken ct)
    {
        foreach (SeverityScale scale in scales)
        {
            if (await db.StudentSeverities.AnyAsync(x => x.ScaleId == scale.Id && (x.Value < scale.MinValue || x.Value > scale.MaxValue), ct))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ValidChild(string? code, string? nameAr, string? nameEn) =>
        !string.IsNullOrWhiteSpace(code) && CodePattern().IsMatch(Norm(code)) && !string.IsNullOrWhiteSpace(nameAr) && !string.IsNullOrWhiteSpace(nameEn)
        && nameAr.Length <= 200 && nameEn.Length <= 200;

    private static Guid KeepId(Guid? id, string code, IEnumerable<(Guid Id, string Code)>? existing)
    {
        List<(Guid Id, string Code)> list = existing?.ToList() ?? [];
        if (id is { } given && list.Any(x => x.Id == given))
        {
            return given;
        }

        return list.FirstOrDefault(x => x.Code == Norm(code)).Id is var same && same != Guid.Empty ? same : Guid.CreateVersion7();
    }

    private static string Norm(string code) => code.Trim().ToUpperInvariant();

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed class ListDiagnosesHandler(DiagnosisDbContext db) : IQueryHandler<ListDiagnosesQuery, PageResponse<DiagnosisListItem>>
{
    public async Task<Result<PageResponse<DiagnosisListItem>>> HandleAsync(ListDiagnosesQuery query, CancellationToken ct = default)
    {
        IQueryable<DiagnosisDefinition> rows = db.Diagnoses.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string pattern = $"%{query.Search.Trim()}%";
            rows = rows.Where(d => EF.Functions.ILike(d.Code, pattern) || EF.Functions.ILike(d.NameAr, pattern) || EF.Functions.ILike(d.NameEn, pattern));
        }

        if (query.CategoryId is { } category)
        {
            List<Guid> tree = [category];
            List<(Guid Id, Guid? ParentId)> all = [.. (await db.Categories.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToListAsync(ct)).Select(c => (c.Id, c.ParentId))];
            for (int i = 0; i < tree.Count; i++)
            {
                tree.AddRange(all.Where(c => c.ParentId == tree[i]).Select(c => c.Id));
            }

            rows = rows.Where(d => tree.Contains(d.CategoryId));
        }

        rows = query.Status switch
        {
            "Active" => rows.Where(d => d.IsActive),
            "Inactive" => rows.Where(d => !d.IsActive),
            _ => rows,
        };
        rows = query.Review switch
        {
            "Reviewed" => rows.Where(d => d.ReviewedAt != null),
            "NotReviewed" => rows.Where(d => d.ReviewedAt == null),
            _ => rows,
        };

        int page = Math.Max(1, query.Page);
        int size = Math.Clamp(query.PageSize, 1, 200);
        int total = await rows.CountAsync(ct);
        List<DiagnosisDefinition> items = await rows.IgnoreAutoIncludes().Include(d => d.Codes)
            .OrderBy(d => d.Sequence).ThenBy(d => d.Code).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        Guid[] ids = [.. items.Select(d => d.Id)];
        Dictionary<Guid, int> metrics = await db.Metrics.Where(m => m.DiagnosisId != null && ids.Contains(m.DiagnosisId.Value))
            .GroupBy(m => m.DiagnosisId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        Dictionary<Guid, DiagnosisCategory> categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        List<DiagnosisListItem> mapped =
        [
            .. items.Select(d => new DiagnosisListItem(
                d.Id, d.Code, d.NameAr, d.NameEn, d.CategoryId, categories[d.CategoryId].NameAr, categories[d.CategoryId].NameEn,
                [.. d.Codes.Select(DiagnosisReads.ToDto)], d.IsActive, d.IsFormal, d.ReviewedAt, metrics.GetValueOrDefault(d.Id))),
        ];
        return new PageResponse<DiagnosisListItem>(mapped, page, size, total);
    }
}

internal sealed class LookupDiagnosesHandler(DiagnosisDbContext db) : IQueryHandler<LookupDiagnosesQuery, IReadOnlyList<DiagnosisLookupItem>>
{
    public async Task<Result<IReadOnlyList<DiagnosisLookupItem>>> HandleAsync(LookupDiagnosesQuery query, CancellationToken ct = default)
    {
        IQueryable<DiagnosisDefinition> rows = db.Diagnoses.AsNoTracking().Where(d => query.IncludeInactive || d.IsActive);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string pattern = $"%{query.Search.Trim()}%";
            rows = rows.Where(d => EF.Functions.ILike(d.Code, pattern) || EF.Functions.ILike(d.NameAr, pattern) || EF.Functions.ILike(d.NameEn, pattern));
        }

        Dictionary<Guid, DiagnosisCategory> categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        // Names only: no child tables.
        var items = await rows.IgnoreAutoIncludes().OrderBy(d => d.Sequence).ThenBy(d => d.NameEn).Take(500)
            .Select(d => new { d.Id, d.Code, d.NameAr, d.NameEn, d.CategoryId, d.IsActive }).ToListAsync(ct);
        return items.Select(d => new DiagnosisLookupItem(d.Id, d.Code, d.NameAr, d.NameEn, d.CategoryId, categories[d.CategoryId].NameAr,
            categories[d.CategoryId].NameEn, d.IsActive)).ToList();
    }
}

internal sealed class GetDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads) : IQueryHandler<GetDiagnosisQuery, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(GetDiagnosisQuery query, CancellationToken ct = default) =>
        await db.Diagnoses.AsNoTracking().SingleOrDefaultAsync(d => d.Id == query.Id, ct) is { } d
            ? await reads.DetailsAsync(d, ct)
            : DiagnosisErrors.DiagnosisNotFound;
}

internal sealed class CreateDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads, TimeProvider clock) : ICommandHandler<CreateDiagnosisCommand, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(CreateDiagnosisCommand command, CancellationToken ct = default)
    {
        DiagnosisInput input = command.Input;
        string code = (input.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (!DiagnosisReads.CodePattern().IsMatch(code) || DiagnosisReads.Build(input, null) is not { } children)
        {
            return DiagnosisErrors.DefinitionInvalid;
        }

        if (await db.Diagnoses.AnyAsync(d => d.Code == code, ct))
        {
            return DiagnosisErrors.DiagnosisCodeTaken;
        }

        if (!await db.Categories.AnyAsync(c => c.Id == input.CategoryId && c.IsActive, ct))
        {
            return DiagnosisErrors.CategoryInactive;
        }

        var diagnosis = DiagnosisDefinition.Create(null, code, clock.GetUtcNow());
        diagnosis.Set(input.CategoryId, input.NameAr, input.NameEn, input.DescriptionAr, input.DescriptionEn, input.IsFormal, input.IsComposite,
            children.Item1, children.Item2, children.Item3, children.Item4);
        diagnosis.SetSequence((await db.Diagnoses.MaxAsync(d => (int?)d.Sequence, ct) ?? 0) + 1);
        db.Diagnoses.Add(diagnosis);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(diagnosis, ct);
    }
}

internal sealed class UpdateDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads) : ICommandHandler<UpdateDiagnosisCommand, DiagnosisDetails>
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

        DiagnosisInput input = command.Input;
        if (!string.IsNullOrWhiteSpace(input.Code) && input.Code.Trim().ToUpperInvariant() != diagnosis.Code)
        {
            return DiagnosisErrors.CodeImmutable;
        }

        if (DiagnosisReads.Build(input, diagnosis) is not { } children)
        {
            return DiagnosisErrors.DefinitionInvalid;
        }

        if (input.CategoryId != diagnosis.CategoryId && !await db.Categories.AnyAsync(c => c.Id == input.CategoryId && c.IsActive, ct))
        {
            return DiagnosisErrors.CategoryInactive;
        }

        HashSet<Guid> kept =
        [
            .. children.Item2.Select(s => s.Id), .. children.Item3.Select(s => s.Id), .. children.Item4.SelectMany(f => f.Options.Select(o => o.Id).Prepend(f.Id)),
        ];
        HashSet<Guid> used = await reads.UsedChildIdsAsync(diagnosis.Id, ct);
        if (diagnosis.ChildIds().Any(id => used.Contains(id) && !kept.Contains(id)) || !await reads.RangesKeepValuesAsync(children.Item3, ct))
        {
            return DiagnosisErrors.ChildInUse;
        }

        // A scale or field that students' records use keeps its side setting and its kind: their values would no
        // longer fit (a value without a side on a per-ear scale, a number on a text field).
        if (diagnosis.Scales.Any(old => used.Contains(old.Id) && children.Item3.FirstOrDefault(n => n.Id == old.Id) is { } now && now.PerSide != old.PerSide)
            || diagnosis.Fields.Any(old => used.Contains(old.Id) && children.Item4.FirstOrDefault(n => n.Id == old.Id) is { } now
                && (now.Kind != old.Kind || now.PerSide != old.PerSide)))
        {
            return DiagnosisErrors.ChildInUse;
        }

        diagnosis.Set(input.CategoryId, input.NameAr, input.NameEn, input.DescriptionAr, input.DescriptionEn, input.IsFormal, input.IsComposite,
            children.Item1, children.Item2, children.Item3, children.Item4);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(diagnosis, ct);
    }
}

internal sealed class SetDiagnosisStatusHandler(DiagnosisDbContext db, DiagnosisReads reads) : ICommandHandler<SetDiagnosisStatusCommand, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(SetDiagnosisStatusCommand command, CancellationToken ct = default)
    {
        if (await db.Diagnoses.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        diagnosis.SetActive(command.Active);
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(diagnosis, ct);
    }
}

internal sealed class ReviewDiagnosisHandler(DiagnosisDbContext db, DiagnosisReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<ReviewDiagnosisCommand, DiagnosisDetails>
{
    public async Task<Result<DiagnosisDetails>> HandleAsync(ReviewDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await db.Diagnoses.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        diagnosis.Review(access.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(diagnosis, ct);
    }
}

internal sealed class DeleteDiagnosisHandler(DiagnosisDbContext db) : ICommandHandler<DeleteDiagnosisCommand>
{
    public async Task<Result> HandleAsync(DeleteDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await db.Diagnoses.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        if (await db.StudentDiagnoses.AnyAsync(s => s.DiagnosisId == diagnosis.Id, ct))
        {
            return DiagnosisErrors.DiagnosisInUse;
        }

        db.Diagnoses.Remove(diagnosis);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ListNoorCategoriesHandler(DiagnosisDbContext db) : IQueryHandler<ListNoorCategoriesQuery, IReadOnlyList<NamedItem>>
{
    public async Task<Result<IReadOnlyList<NamedItem>>> HandleAsync(ListNoorCategoriesQuery query, CancellationToken ct = default) =>
        await db.NoorCategories.AsNoTracking().Where(n => n.IsActive).OrderBy(n => n.Sequence)
            .Select(n => new NamedItem(n.Id, n.Code, n.NameAr, n.NameEn)).ToListAsync(ct);
}

internal sealed class ListInstrumentsHandler(DiagnosisDbContext db) : IQueryHandler<ListInstrumentsQuery, IReadOnlyList<NamedItem>>
{
    public async Task<Result<IReadOnlyList<NamedItem>>> HandleAsync(ListInstrumentsQuery query, CancellationToken ct = default) =>
        await db.Instruments.AsNoTracking().Where(n => n.IsActive).OrderBy(n => n.Sequence)
            .Select(n => new NamedItem(n.Id, n.Code, n.NameAr, n.NameEn)).ToListAsync(ct);
}
