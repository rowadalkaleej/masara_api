using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Education.Contracts;
using Education.Contracts.Operations;
using Education.Domain;
using Education.Domain.Operations;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Education.Application.Features.Operations;

internal sealed class ListGradeSubjectsHandler(EducationDbContext db, IScopeContext scope)
    : IQueryHandler<ListGradeSubjectsQuery, IReadOnlyList<GradeSubjectItem>>
{
    public async Task<Result<IReadOnlyList<GradeSubjectItem>>> HandleAsync(ListGradeSubjectsQuery query, CancellationToken ct = default)
    {
        IQueryable<GradeSubject> rows = db.GradeSubjects.AsNoTracking().Where(g => g.CompanyId == scope.CompanyId);
        if (query.GradeId is { } grade)
        {
            rows = rows.Where(g => g.GradeId == grade);
        }

        if (query.SubjectId is { } subject)
        {
            rows = rows.Where(g => g.SubjectId == subject);
        }

        if (!query.AllPrograms)
        {
            rows = rows.Where(g => g.ProgramId == query.ProgramId);
        }

        return (await rows.ToListAsync(ct)).Select(Map).ToList();
    }

    internal static GradeSubjectItem Map(GradeSubject g) =>
        new(g.Id, g.GradeId, g.SubjectId, g.ProgramId, g.Requirement.ToString(), g.IsActive);
}

/// <summary>Sets one grade's row of the grade × subject matrix (FR-EDU-050…053). Removing deactivates.</summary>
internal sealed class SetGradeSubjectsHandler(EducationDbContext db, IScopeContext scope, IDefinitionDirectory directory)
    : ICommandHandler<SetGradeSubjectsCommand, IReadOnlyList<GradeSubjectItem>>
{
    public async Task<Result<IReadOnlyList<GradeSubjectItem>>> HandleAsync(SetGradeSubjectsCommand command, CancellationToken ct = default)
    {
        List<FieldError> errors = [];
        Dictionary<Guid, SubjectRequirement?> wanted = [];
        foreach (GradeSubjectCell cell in command.Cells)
        {
            SubjectRequirement? requirement = null;
            if (cell.Requirement is { } text)
            {
                if (!Enum.TryParse(text, true, out SubjectRequirement parsed))
                {
                    errors.Add(new("cells", "validation.invalid", "Mandatory, Elective or null."));
                    continue;
                }

                requirement = parsed;
            }

            wanted[cell.SubjectId] = requirement;
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        Guid[] ids = [command.GradeId, .. wanted.Keys, .. command.ProgramId is { } p ? new[] { p } : []];
        IReadOnlyList<DefinitionSummary> found = await directory.GetManyAsync(ids, ct);
        if (found.FirstOrDefault(f => f.Id == command.GradeId) is not { Type: EducationDefinitions.Grade }
            || command.ProgramId is { } programId && found.FirstOrDefault(f => f.Id == programId) is not { Type: EducationDefinitions.Program }
            || wanted.Keys.Any(s => found.FirstOrDefault(f => f.Id == s) is not { Type: EducationDefinitions.Subject }))
        {
            return EducationErrors.GradeSubjectInvalid;
        }

        List<GradeSubject> existing = await db.GradeSubjects
            .Where(g => g.CompanyId == scope.CompanyId && g.GradeId == command.GradeId && g.ProgramId == command.ProgramId).ToListAsync(ct);
        foreach ((Guid subjectId, SubjectRequirement? requirement) in wanted)
        {
            GradeSubject? row = existing.FirstOrDefault(e => e.SubjectId == subjectId);
            if (row is not null)
            {
                row.Set(requirement);
                continue;
            }

            if (requirement is null)
            {
                continue;
            }

            if (!found.First(f => f.Id == subjectId).IsEffectivelyActive || !found.First(f => f.Id == command.GradeId).IsEffectivelyActive)
            {
                return EducationErrors.GradeSubjectInvalid;
            }

            var created = GradeSubject.Create(scope.CompanyId, command.GradeId, subjectId, command.ProgramId, requirement.Value);
            db.GradeSubjects.Add(created);
            existing.Add(created);
        }

        await db.SaveChangesAsync(ct);
        return existing.Select(ListGradeSubjectsHandler.Map).ToList();
    }
}

internal sealed class ListBranchOfferingsHandler(EducationDbContext db, IDefinitionDirectory directory)
    : IQueryHandler<ListBranchOfferingsQuery, IReadOnlyList<OfferingItem>>
{
    public async Task<Result<IReadOnlyList<OfferingItem>>> HandleAsync(ListBranchOfferingsQuery query, CancellationToken ct = default)
    {
        IQueryable<BranchOffering> rows = db.Offerings.AsNoTracking().Where(o => o.BranchId == query.BranchId);
        if (query.Kind is { } k)
        {
            if (!Enum.TryParse(k, true, out OfferingKind kind))
            {
                return new ValidationError([new("kind", "validation.invalid", "Unknown kind.")]);
            }

            rows = rows.Where(o => o.Kind == kind);
        }

        if (query.AcademicYearId is { } year)
        {
            rows = rows.Where(o => o.AcademicYearId == null || o.AcademicYearId == year);
        }

        List<BranchOffering> list = await rows.OrderBy(o => o.Kind).ThenBy(o => o.DefinitionId).ToListAsync(ct);
        return Result.Success(await Offerings.MapAsync(db, directory, list, ct));
    }
}

/// <summary>Adds or changes a branch's selection (FR-EDU-070, FR-SEL-01/02).</summary>
internal sealed class SetBranchOfferingHandler(EducationDbContext db, IScopeContext scope, IDefinitionDirectory directory, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<SetBranchOfferingCommand, OfferingItem>
{
    public async Task<Result<OfferingItem>> HandleAsync(SetBranchOfferingCommand command, CancellationToken ct = default)
    {
        OfferingInput input = command.Input;
        List<FieldError> errors = [];
        if (!Enum.TryParse(input.Kind, true, out OfferingKind kind))
        {
            errors.Add(new("kind", "validation.invalid", "Stage, Grade, Subject, Program or GradeSubject."));
        }

        SelectionStatus status = SelectionStatus.Available;
        if (input.Status is { } s && !Enum.TryParse(s, true, out status))
        {
            errors.Add(new("status", "validation.invalid", "Available, TemporarilyUnavailable or Discontinued."));
        }

        if (input.NoteAr is { Length: > 500 } || input.NoteEn is { Length: > 500 })
        {
            errors.Add(new("note", "validation.too_long", "At most 500 characters."));
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        if (input.AcademicYearId is { } yearId && !await db.AcademicYears.AnyAsync(y => y.Id == yearId && y.CompanyId == scope.CompanyId, ct))
        {
            return EducationErrors.YearNotFound;
        }

        BranchOffering? row = await db.Offerings.FirstOrDefaultAsync(o => o.BranchId == command.BranchId && o.Kind == kind
            && o.DefinitionId == input.DefinitionId && o.AcademicYearId == input.AcademicYearId, ct);
        (bool exists, bool active) = await Offerings.DefinitionStateAsync(db, directory, scope.CompanyId, kind, input.DefinitionId, ct);
        if (!exists)
        {
            return EducationErrors.OfferingDefinitionInvalid;
        }

        if (!active && status != SelectionStatus.Discontinued && (row is null || row.Status == SelectionStatus.Discontinued))
        {
            return EducationErrors.OfferingDefinitionInactive;
        }

        if (row is null)
        {
            row = BranchOffering.Create(command.BranchId, kind, input.DefinitionId, input.AcademicYearId);
            db.Offerings.Add(row);
        }

        row.Set(status, input.UnavailableUntil, input.NoteAr, input.NoteEn, clock.GetUtcNow(), user.UserId);
        await db.SaveChangesAsync(ct);
        return (await Offerings.MapAsync(db, directory, [row], ct))[0];
    }
}

/// <summary>Branches × definitions of one kind (FR-EDU-073), for the branches the caller may view.</summary>
internal sealed class GetOfferingsMatrixHandler(EducationDbContext db, IScopeContext scope, IBranchDirectory branches)
    : IQueryHandler<GetOfferingsMatrixQuery, SelectionMatrix>
{
    public async Task<Result<SelectionMatrix>> HandleAsync(GetOfferingsMatrixQuery query, CancellationToken ct = default)
    {
        if (!Enum.TryParse(query.Kind, true, out OfferingKind kind))
        {
            return new ValidationError([new("kind", "validation.invalid", "Unknown kind.")]);
        }

        IReadOnlySet<Guid> visible = await scope.GetAccessibleBranchIdsAsync(EducationPermissions.OfferingsView, ct);
        IReadOnlySet<Guid> manageable = await scope.GetAccessibleBranchIdsAsync(EducationPermissions.OfferingsManage, ct);
        List<BranchSummary> all = [.. (await branches.GetAllAsync(scope.CompanyId, ct)).Where(b => visible.Contains(b.Id)).OrderBy(b => b.Code)];
        Guid[] ids = [.. all.Select(b => b.Id)];
        List<BranchOffering> rows = await db.Offerings.AsNoTracking()
            .Where(o => ids.Contains(o.BranchId) && o.Kind == kind && (o.AcademicYearId == null || o.AcademicYearId == query.AcademicYearId))
            .ToListAsync(ct);
        return new SelectionMatrix(kind.ToString(),
            [.. all.Select(b => new MatrixBranch(b.Id, b.Code, b.NameAr, b.NameEn, b.IsActive, manageable.Contains(b.Id)))],
            [.. rows.GroupBy(r => (r.BranchId, r.DefinitionId))
                .Select(g => g.OrderByDescending(r => r.AcademicYearId is not null).First())
                .Select(r => new MatrixCell(r.BranchId, r.DefinitionId, r.Status.ToString(), r.UnavailableUntil))]);
    }
}

internal static class Offerings
{
    public static string? TypeOf(OfferingKind kind) => kind switch
    {
        OfferingKind.Stage => EducationDefinitions.Stage,
        OfferingKind.Grade => EducationDefinitions.Grade,
        OfferingKind.Subject => EducationDefinitions.Subject,
        OfferingKind.Program => EducationDefinitions.Program,
        _ => null,
    };

    public static async Task<(bool Exists, bool Active)> DefinitionStateAsync(
        EducationDbContext db, IDefinitionDirectory directory, Guid companyId, OfferingKind kind, Guid id, CancellationToken ct)
    {
        if (kind == OfferingKind.GradeSubject)
        {
            GradeSubject? gs = await db.GradeSubjects.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == companyId, ct);
            return gs is null ? (false, false) : (true, gs.IsActive);
        }

        DefinitionSummary? summary = await directory.GetAsync(id, ct);
        return summary is null || summary.Type != TypeOf(kind) ? (false, false) : (true, summary.IsEffectivelyActive);
    }

    public static async Task<IReadOnlyList<OfferingItem>> MapAsync(
        EducationDbContext db, IDefinitionDirectory directory, IReadOnlyList<BranchOffering> rows, CancellationToken ct)
    {
        IReadOnlyList<DefinitionSummary> definitions = await directory.GetManyAsync(rows.Where(r => r.Kind != OfferingKind.GradeSubject).Select(r => r.DefinitionId), ct);
        Guid[] gsIds = [.. rows.Where(r => r.Kind == OfferingKind.GradeSubject).Select(r => r.DefinitionId)];
        HashSet<Guid> activeGs = [.. await db.GradeSubjects.AsNoTracking().Where(g => gsIds.Contains(g.Id) && g.IsActive).Select(g => g.Id).ToListAsync(ct)];
        return
        [
            .. rows.Select(o => new OfferingItem(
                o.Id, o.BranchId, o.Kind.ToString(), o.DefinitionId, o.AcademicYearId, o.Status.ToString(), o.UnavailableUntil, o.NoteAr, o.NoteEn,
                o.Kind == OfferingKind.GradeSubject ? activeGs.Contains(o.DefinitionId) : definitions.FirstOrDefault(d => d.Id == o.DefinitionId)?.IsEffectivelyActive == true,
                o.UpdatedAt, o.Version)),
        ];
    }

    /// <summary>D6: a group's program, stage or grade must be offered by its branch, for every year or that year.</summary>
    public static Task<bool> IsOfferedAsync(EducationDbContext db, Guid branchId, OfferingKind kind, Guid id, Guid? yearId, CancellationToken ct) =>
        db.Offerings.AsNoTracking().AnyAsync(o => o.BranchId == branchId && o.Kind == kind && o.DefinitionId == id
            && o.Status != SelectionStatus.Discontinued && (o.AcademicYearId == null || o.AcademicYearId == yearId), ct);
}
