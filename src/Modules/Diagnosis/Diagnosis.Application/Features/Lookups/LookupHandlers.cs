using System.Text.RegularExpressions;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using Catalog.Contracts;
using Diagnosis.Application.Features;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Lookups;
using Diagnosis.Domain;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using BuildingBlocks;

namespace Diagnosis.Application.Features.Lookups;

/// <summary>Disciplines, evaluation types, the rating and the domain defaults (revision 2, C1, C3, C4).</summary>
internal sealed partial class LookupReads(DiagnosisDbContext db)
{
    [GeneratedRegex("^[A-Z0-9_-]{2,40}$")]
    public static partial Regex CodePattern();

    public async Task<Dictionary<Guid, Discipline>> DisciplinesAsync(CancellationToken ct) =>
        await db.Disciplines.AsNoTracking().ToDictionaryAsync(d => d.Id, ct);

    public async Task<Dictionary<Guid, EvaluationType>> TypesAsync(CancellationToken ct) =>
        await db.EvaluationTypes.AsNoTracking().ToDictionaryAsync(d => d.Id, ct);

    /// <summary>Domain id → default discipline id.</summary>
    public async Task<Dictionary<Guid, Guid>> DomainDefaultsAsync(CancellationToken ct) =>
        await db.DomainDisciplines.AsNoTracking().ToDictionaryAsync(d => d.DomainId, d => d.DisciplineId, ct);

    public async Task<Rating> RatingAsync(CancellationToken ct)
    {
        List<RatingLevel> levels = await db.RatingLevels.AsNoTracking().OrderBy(l => l.Value).ToListAsync(ct);
        int weakBelow = await db.RatingSettings.AsNoTracking().Select(s => (int?)s.WeakBelow).SingleOrDefaultAsync(ct) ?? RatingSettings.DefaultWeakBelow;
        return new Rating([.. levels.Select(l => new RatingLevelItem(l.Value, l.MeaningAr, l.MeaningEn))], weakBelow);
    }

    public async Task<DisciplineItem> ItemAsync(Discipline d, CancellationToken ct) => Map(d, await DisciplineInUseAsync(d.Id, ct));

    public static DisciplineItem Map(Discipline d, bool inUse) =>
        new(d.Id, d.Code, d.NameAr, d.NameEn, d.NeedsSubject, d.SpecializationId, d.Sequence, d.IsActive, inUse, d.Version);

    public async Task<bool> DisciplineInUseAsync(Guid id, CancellationToken ct) =>
        await db.Metrics.AnyAsync(m => m.DisciplineId == id, ct) || await db.CareTeam.AnyAsync(m => m.DisciplineId == id, ct)
        || await db.Sections.AnyAsync(s => s.DisciplineId == id, ct) || await db.DomainDisciplines.AnyAsync(d => d.DisciplineId == id, ct);

    public async Task<EvaluationTypeItem> ItemAsync(EvaluationType t, CancellationToken ct) =>
        Map(t, await db.Evaluations.AnyAsync(e => e.TypeId == t.Id, ct));

    public static EvaluationTypeItem Map(EvaluationType t, bool inUse) =>
        new(t.Id, t.Code, t.NameAr, t.NameEn, t.Purpose.ToString(), t.Sequence, t.IsActive, inUse, t.Version);

    public static bool Valid(string? code, string? nameAr, string? nameEn) =>
        !string.IsNullOrWhiteSpace(code) && CodePattern().IsMatch(code.Trim().ToUpperInvariant()) && !string.IsNullOrWhiteSpace(nameAr)
        && !string.IsNullOrWhiteSpace(nameEn) && nameAr.Trim().Length <= 200 && nameEn.Trim().Length <= 200;
}

// ---------------------------------------------------------------- disciplines

internal sealed class ListDisciplinesHandler(DiagnosisDbContext db) : IQueryHandler<ListDisciplinesQuery, IReadOnlyList<DisciplineItem>>
{
    public async Task<Result<IReadOnlyList<DisciplineItem>>> HandleAsync(ListDisciplinesQuery query, CancellationToken ct = default)
    {
        List<Discipline> rows = await db.Disciplines.AsNoTracking().Where(d => query.IncludeInactive || d.IsActive).OrderBy(d => d.Sequence).ThenBy(d => d.Code)
            .ToListAsync(ct);
        HashSet<Guid> used =
        [
            .. await db.Metrics.Select(m => m.DisciplineId).Distinct().ToListAsync(ct),
            .. await db.CareTeam.Select(m => m.DisciplineId).Distinct().ToListAsync(ct),
            .. await db.Sections.Select(m => m.DisciplineId).Distinct().ToListAsync(ct),
            .. await db.DomainDisciplines.Select(m => m.DisciplineId).Distinct().ToListAsync(ct),
        ];
        return rows.Select(d => LookupReads.Map(d, used.Contains(d.Id))).ToList();
    }
}

internal sealed class CreateDisciplineHandler(DiagnosisDbContext db, LookupReads reads, TimeProvider clock) : ICommandHandler<CreateDisciplineCommand, DisciplineItem>
{
    public async Task<Result<DisciplineItem>> HandleAsync(CreateDisciplineCommand command, CancellationToken ct = default)
    {
        DisciplineInput input = command.Input;
        if (!LookupReads.Valid(input.Code, input.NameAr, input.NameEn))
        {
            return DiagnosisErrors.DisciplineInvalid;
        }

        string code = input.Code.Trim().ToUpperInvariant();
        if (await db.Disciplines.AnyAsync(d => d.Code == code, ct))
        {
            return DiagnosisErrors.DisciplineCodeTaken;
        }

        int sequence = (await db.Disciplines.MaxAsync(d => (int?)d.Sequence, ct) ?? 0) + 1;
        var discipline = Discipline.Create(null, code, clock.GetUtcNow());
        discipline.Set(input.NameAr, input.NameEn, input.NeedsSubject, input.SpecializationId, sequence);
        db.Disciplines.Add(discipline);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(discipline, ct);
    }
}

internal sealed class UpdateDisciplineHandler(DiagnosisDbContext db, LookupReads reads) : ICommandHandler<UpdateDisciplineCommand, DisciplineItem>
{
    public async Task<Result<DisciplineItem>> HandleAsync(UpdateDisciplineCommand command, CancellationToken ct = default)
    {
        if (await db.Disciplines.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } discipline)
        {
            return DiagnosisErrors.DisciplineNotFound;
        }

        if (command.ExpectedVersion is { } v && v != discipline.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        DisciplineInput input = command.Input;
        if (!LookupReads.Valid(input.Code, input.NameAr, input.NameEn))
        {
            return DiagnosisErrors.DisciplineInvalid;
        }

        if (input.Code.Trim().ToUpperInvariant() != discipline.Code)
        {
            return DiagnosisErrors.CodeImmutable;
        }

        // Splitting a discipline per subject (or not) changes existing sections: only while unused.
        if (input.NeedsSubject != discipline.NeedsSubject && await reads.DisciplineInUseAsync(discipline.Id, ct))
        {
            return DiagnosisErrors.DisciplineInUse;
        }

        discipline.Set(input.NameAr, input.NameEn, input.NeedsSubject, input.SpecializationId, discipline.Sequence);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(discipline, ct);
    }
}

internal sealed class SetDisciplineStatusHandler(DiagnosisDbContext db, LookupReads reads) : ICommandHandler<SetDisciplineStatusCommand, DisciplineItem>
{
    public async Task<Result<DisciplineItem>> HandleAsync(SetDisciplineStatusCommand command, CancellationToken ct = default)
    {
        if (await db.Disciplines.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } discipline)
        {
            return DiagnosisErrors.DisciplineNotFound;
        }

        discipline.SetActive(command.Active);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(discipline, ct);
    }
}

internal sealed class DeleteDisciplineHandler(DiagnosisDbContext db, LookupReads reads) : ICommandHandler<DeleteDisciplineCommand>
{
    public async Task<Result> HandleAsync(DeleteDisciplineCommand command, CancellationToken ct = default)
    {
        if (await db.Disciplines.SingleOrDefaultAsync(d => d.Id == command.Id, ct) is not { } discipline)
        {
            return DiagnosisErrors.DisciplineNotFound;
        }

        if (await reads.DisciplineInUseAsync(discipline.Id, ct))
        {
            return DiagnosisErrors.DisciplineInUse;
        }

        db.Disciplines.Remove(discipline);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ReorderDisciplinesHandler(DiagnosisDbContext db) : ICommandHandler<ReorderDisciplinesCommand>
{
    public async Task<Result> HandleAsync(ReorderDisciplinesCommand command, CancellationToken ct = default)
    {
        List<Discipline> all = await db.Disciplines.ToListAsync(ct);
        if (command.OrderedIds.Count != all.Count || command.OrderedIds.Distinct().Count() != all.Count || command.OrderedIds.Any(id => all.All(d => d.Id != id)))
        {
            return DiagnosisErrors.DisciplineInvalid;
        }

        for (int i = 0; i < command.OrderedIds.Count; i++)
        {
            Discipline d = all.Single(x => x.Id == command.OrderedIds[i]);
            d.Set(d.NameAr, d.NameEn, d.NeedsSubject, d.SpecializationId, i + 1);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------------------------------------------------------- evaluation types

internal sealed class ListEvaluationTypesHandler(DiagnosisDbContext db) : IQueryHandler<ListEvaluationTypesQuery, IReadOnlyList<EvaluationTypeItem>>
{
    public async Task<Result<IReadOnlyList<EvaluationTypeItem>>> HandleAsync(ListEvaluationTypesQuery query, CancellationToken ct = default)
    {
        List<EvaluationType> rows = await db.EvaluationTypes.AsNoTracking().Where(t => query.IncludeInactive || t.IsActive).OrderBy(t => t.Sequence)
            .ThenBy(t => t.Code).ToListAsync(ct);
        HashSet<Guid> used = [.. await db.Evaluations.Select(e => e.TypeId).Distinct().ToListAsync(ct)];
        return rows.Select(t => LookupReads.Map(t, used.Contains(t.Id))).ToList();
    }
}

internal static class TypeRules
{
    /// <summary>Only one active type may carry the Initial or the Review purpose.</summary>
    public static async Task<bool> PurposeTakenAsync(DiagnosisDbContext db, EvaluationPurpose purpose, Guid? self, CancellationToken ct) =>
        purpose != EvaluationPurpose.Other && await db.EvaluationTypes.AnyAsync(t => t.IsActive && t.Purpose == purpose && t.Id != self, ct);
}

internal sealed class CreateEvaluationTypeHandler(DiagnosisDbContext db, LookupReads reads, TimeProvider clock)
    : ICommandHandler<CreateEvaluationTypeCommand, EvaluationTypeItem>
{
    public async Task<Result<EvaluationTypeItem>> HandleAsync(CreateEvaluationTypeCommand command, CancellationToken ct = default)
    {
        EvaluationTypeInput input = command.Input;
        if (!LookupReads.Valid(input.Code, input.NameAr, input.NameEn) || !Enums.TryParse(input.Purpose, out EvaluationPurpose purpose))
        {
            return DiagnosisErrors.TypeInvalid;
        }

        string code = input.Code.Trim().ToUpperInvariant();
        if (await db.EvaluationTypes.AnyAsync(t => t.Code == code, ct))
        {
            return DiagnosisErrors.TypeCodeTaken;
        }

        if (await TypeRules.PurposeTakenAsync(db, purpose, null, ct))
        {
            return DiagnosisErrors.PurposeTaken;
        }

        int sequence = (await db.EvaluationTypes.MaxAsync(t => (int?)t.Sequence, ct) ?? 0) + 1;
        var type = EvaluationType.Create(null, code, purpose, clock.GetUtcNow());
        type.Set(input.NameAr, input.NameEn, sequence);
        db.EvaluationTypes.Add(type);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(type, ct);
    }
}

internal sealed class UpdateEvaluationTypeHandler(DiagnosisDbContext db, LookupReads reads) : ICommandHandler<UpdateEvaluationTypeCommand, EvaluationTypeItem>
{
    public async Task<Result<EvaluationTypeItem>> HandleAsync(UpdateEvaluationTypeCommand command, CancellationToken ct = default)
    {
        if (await db.EvaluationTypes.SingleOrDefaultAsync(t => t.Id == command.Id, ct) is not { } type)
        {
            return DiagnosisErrors.TypeNotFound;
        }

        if (command.ExpectedVersion is { } v && v != type.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        EvaluationTypeInput input = command.Input;
        if (!LookupReads.Valid(input.Code, input.NameAr, input.NameEn) || !Enums.TryParse(input.Purpose, out EvaluationPurpose purpose))
        {
            return DiagnosisErrors.TypeInvalid;
        }

        if (input.Code.Trim().ToUpperInvariant() != type.Code)
        {
            return DiagnosisErrors.CodeImmutable;
        }

        if (purpose != type.Purpose)
        {
            return DiagnosisErrors.PurposeImmutable;
        }

        type.Set(input.NameAr, input.NameEn, type.Sequence);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(type, ct);
    }
}

internal sealed class SetEvaluationTypeStatusHandler(DiagnosisDbContext db, LookupReads reads) : ICommandHandler<SetEvaluationTypeStatusCommand, EvaluationTypeItem>
{
    public async Task<Result<EvaluationTypeItem>> HandleAsync(SetEvaluationTypeStatusCommand command, CancellationToken ct = default)
    {
        if (await db.EvaluationTypes.SingleOrDefaultAsync(t => t.Id == command.Id, ct) is not { } type)
        {
            return DiagnosisErrors.TypeNotFound;
        }

        if (command.Active && !type.IsActive && await TypeRules.PurposeTakenAsync(db, type.Purpose, type.Id, ct))
        {
            return DiagnosisErrors.PurposeTaken;
        }

        type.SetActive(command.Active);
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(type, ct);
    }
}

internal sealed class DeleteEvaluationTypeHandler(DiagnosisDbContext db) : ICommandHandler<DeleteEvaluationTypeCommand>
{
    public async Task<Result> HandleAsync(DeleteEvaluationTypeCommand command, CancellationToken ct = default)
    {
        if (await db.EvaluationTypes.SingleOrDefaultAsync(t => t.Id == command.Id, ct) is not { } type)
        {
            return DiagnosisErrors.TypeNotFound;
        }

        if (await db.Evaluations.AnyAsync(e => e.TypeId == type.Id, ct))
        {
            return DiagnosisErrors.TypeInUse;
        }

        db.EvaluationTypes.Remove(type);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ReorderEvaluationTypesHandler(DiagnosisDbContext db) : ICommandHandler<ReorderEvaluationTypesCommand>
{
    public async Task<Result> HandleAsync(ReorderEvaluationTypesCommand command, CancellationToken ct = default)
    {
        List<EvaluationType> all = await db.EvaluationTypes.ToListAsync(ct);
        if (command.OrderedIds.Count != all.Count || command.OrderedIds.Distinct().Count() != all.Count || command.OrderedIds.Any(id => all.All(t => t.Id != id)))
        {
            return DiagnosisErrors.TypeInvalid;
        }

        for (int i = 0; i < command.OrderedIds.Count; i++)
        {
            EvaluationType t = all.Single(x => x.Id == command.OrderedIds[i]);
            t.Set(t.NameAr, t.NameEn, i + 1);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------------------------------------------------------- rating (0–10) and the weak-point line

internal sealed class GetRatingHandler(LookupReads reads, DiagnosisAccess access) : IQueryHandler<GetRatingQuery, Rating>
{
    public async Task<Result<Rating>> HandleAsync(GetRatingQuery query, CancellationToken ct = default) =>
        await reads.RatingAsync(ct) with { CanSetDefault = await access.HoldsOrganizationWideAsync(DiagnosisPermissions.EvaluationsApprove, ct) };
}

internal sealed class SetRatingLevelsHandler(DiagnosisDbContext db, LookupReads reads) : ICommandHandler<SetRatingLevelsCommand, Rating>
{
    public async Task<Result<Rating>> HandleAsync(SetRatingLevelsCommand command, CancellationToken ct = default)
    {
        int count = RatingLevel.Highest - RatingLevel.Lowest + 1;
        if (command.Levels.Count != count || command.Levels.Select(l => l.Value).Distinct().Count() != count
            || command.Levels.Any(l => l.Value is < RatingLevel.Lowest or > RatingLevel.Highest || string.IsNullOrWhiteSpace(l.MeaningAr)
                || string.IsNullOrWhiteSpace(l.MeaningEn) || l.MeaningAr.Trim().Length > 200 || l.MeaningEn.Trim().Length > 200))
        {
            return DiagnosisErrors.RatingInvalid;
        }

        Dictionary<int, RatingLevel> current = await db.RatingLevels.ToDictionaryAsync(l => l.Value, ct);
        foreach (RatingLevelItem level in command.Levels)
        {
            if (current.TryGetValue(level.Value, out RatingLevel? row))
            {
                row.Set(level.MeaningAr, level.MeaningEn);
            }
            else
            {
                db.RatingLevels.Add(RatingLevel.Create(level.Value, level.MeaningAr, level.MeaningEn));
            }
        }

        await db.SaveChangesAsync(ct);
        return await reads.RatingAsync(ct);
    }
}

/// <summary>The default line is one for the whole school, so only a school-wide approver (a platform role such as the
/// Special Education Supervisor) changes it; a branch approver moves the line of a single evaluation instead.</summary>
internal sealed class SetWeakBelowHandler(DiagnosisDbContext db, LookupReads reads, DiagnosisAccess access, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<SetWeakBelowCommand, Rating>
{
    public async Task<Result<Rating>> HandleAsync(SetWeakBelowCommand command, CancellationToken ct = default)
    {
        if (!await access.HoldsOrganizationWideAsync(DiagnosisPermissions.EvaluationsApprove, ct))
        {
            return DiagnosisErrors.WeakBelowSchoolWideOnly;
        }

        if (!RatingSettings.Valid(command.WeakBelow))
        {
            return DiagnosisErrors.WeakBelowInvalid;
        }

        if (await db.RatingSettings.SingleOrDefaultAsync(ct) is { } settings)
        {
            settings.Set(command.WeakBelow, user.UserId, clock.GetUtcNow());
        }
        else
        {
            var created = RatingSettings.Create(command.WeakBelow, clock.GetUtcNow());
            created.Set(command.WeakBelow, user.UserId, clock.GetUtcNow());
            db.RatingSettings.Add(created);
        }

        await db.SaveChangesAsync(ct);
        return await reads.RatingAsync(ct) with { CanSetDefault = true };
    }
}

// ---------------------------------------------------------------- domain → discipline defaults

internal sealed class ListDomainDisciplinesHandler(LookupReads reads, ICatalogReader catalog) : IQueryHandler<ListDomainDisciplinesQuery, IReadOnlyList<DomainDisciplineItem>>
{
    public async Task<Result<IReadOnlyList<DomainDisciplineItem>>> HandleAsync(ListDomainDisciplinesQuery query, CancellationToken ct = default)
    {
        Dictionary<Guid, Guid> defaults = await reads.DomainDefaultsAsync(ct);
        IReadOnlyList<CatalogNamed> domains = await catalog.GetDomainsAsync(ct);
        return domains.Where(d => d.IsActive)
            .Select(d => new DomainDisciplineItem(d.Id, d.Code, d.NameAr, d.NameEn, defaults.TryGetValue(d.Id, out Guid x) ? x : null)).ToList();
    }
}

internal sealed class SetDomainDisciplinesHandler(DiagnosisDbContext db, ICatalogReader catalog, IQueryHandler<ListDomainDisciplinesQuery, IReadOnlyList<DomainDisciplineItem>> list)
    : ICommandHandler<SetDomainDisciplinesCommand, IReadOnlyList<DomainDisciplineItem>>
{
    public async Task<Result<IReadOnlyList<DomainDisciplineItem>>> HandleAsync(SetDomainDisciplinesCommand command, CancellationToken ct = default)
    {
        HashSet<Guid> domains = [.. (await catalog.GetDomainsAsync(ct)).Where(d => d.IsActive).Select(d => d.Id)];
        Dictionary<Guid, Discipline> disciplines = await db.Disciplines.AsNoTracking().ToDictionaryAsync(d => d.Id, ct);
        if (command.Items.Select(i => i.DomainId).Distinct().Count() != command.Items.Count || command.Items.Any(i => !domains.Contains(i.DomainId)
                || i.DisciplineId is { } d && (!disciplines.TryGetValue(d, out Discipline? found) || !found.IsActive)))
        {
            return DiagnosisErrors.DomainInvalid;
        }

        Dictionary<Guid, DomainDiscipline> current = await db.DomainDisciplines.ToDictionaryAsync(d => d.DomainId, ct);
        foreach (DomainDisciplineInput item in command.Items)
        {
            if (current.TryGetValue(item.DomainId, out DomainDiscipline? row))
            {
                if (item.DisciplineId is { } d)
                {
                    row.Set(d);
                }
                else
                {
                    db.DomainDisciplines.Remove(row);
                }
            }
            else if (item.DisciplineId is { } d)
            {
                db.DomainDisciplines.Add(DomainDiscipline.Create(item.DomainId, d));
            }
        }

        await db.SaveChangesAsync(ct);
        return await list.HandleAsync(new ListDomainDisciplinesQuery(), ct);
    }
}
