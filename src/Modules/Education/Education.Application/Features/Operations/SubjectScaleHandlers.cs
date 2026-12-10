using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using Education.Contracts;
using Education.Contracts.Operations;
using Education.Domain;
using Education.Domain.Operations;
using Education.Domain.Structure;
using Education.Infrastructure.Persistence;
using Education.Infrastructure.Structure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Education.Application.Features.Operations;

// Students plan S15 / F5: the subject scale on a grade subject, the same every year.

internal sealed class GetGradeSubjectScaleHandler(EducationDbContext db) : IQueryHandler<GetGradeSubjectScaleQuery, GradeSubjectScale>
{
    public async Task<Result<GradeSubjectScale>> HandleAsync(GetGradeSubjectScaleQuery query, CancellationToken ct = default) =>
        await SubjectScales.LoadAsync(db, [query.GradeSubjectId], null, ct) is [var scale]
            ? scale
            : EducationErrors.GradeSubjectNotFound;
}

internal sealed class SetGradeSubjectScaleHandler(EducationDbContext db, IEnumerable<IGradeSubjectMarks> marks) : ICommandHandler<SetGradeSubjectScaleCommand, GradeSubjectScale>
{
    public async Task<Result<GradeSubjectScale>> HandleAsync(SetGradeSubjectScaleCommand command, CancellationToken ct = default)
    {
        if (await db.GradeSubjects.SingleOrDefaultAsync(g => g.Id == command.GradeSubjectId, ct) is not { } link)
        {
            return EducationErrors.GradeSubjectNotFound;
        }

        if (command.ExpectedVersion is { } v && v != link.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (Validate(command, out ResultLayout? layout) is { } invalid)
        {
            return invalid;
        }

        List<GradeSubjectComponent> existing = await db.GradeSubjectComponents.Where(c => c.GradeSubjectId == link.Id).ToListAsync(ct);
        if (await LockedAsync(link, existing, command, layout, ct))
        {
            return EducationErrors.ScaleInUse;
        }

        link.SetScale(command.MaxMark, command.PassMark, command.CreditHours, command.Weight, layout);

        HashSet<Guid> kept = [.. command.Components.Select(c => c.Id).OfType<Guid>()];
        db.GradeSubjectComponents.RemoveRange(existing.Where(c => !kept.Contains(c.Id)));
        int sequence = 0;
        foreach (ScaleComponentInput input in command.Components)
        {
            GradeSubjectComponent? component = input.Id is { } id ? existing.SingleOrDefault(c => c.Id == id) : null;
            if (component is null)
            {
                component = GradeSubjectComponent.Create(link.Id);
                db.GradeSubjectComponents.Add(component);
            }

            component.Set(input.TermSequence, input.NameAr, input.NameEn, input.MaxMark, ++sequence);
        }

        await db.SaveChangesAsync(ct);
        return (await SubjectScales.LoadAsync(db, [link.Id], null, ct))[0];
    }

    /// <summary>Review fix (2026-12-09): the scale is the same every year, so once marks exist the parts that decide
    /// past results stay as they are: the components that have marks (their maximum and term), the subject's maximum
    /// mark and its own layout. Names, the pass mark, credit hours, weight and new components can still change.</summary>
    private async Task<bool> LockedAsync(GradeSubject link, List<GradeSubjectComponent> existing, SetGradeSubjectScaleCommand command,
        ResultLayout? layout, CancellationToken ct)
    {
        GradeSubjectMarkUsage usage = GradeSubjectMarkUsage.None;
        foreach (IGradeSubjectMarks source in marks)
        {
            GradeSubjectMarkUsage found = await source.GetAsync(link.Id, ct);
            if (found.HasEntries)
            {
                usage = found;
                break;
            }
        }

        if (!usage.HasEntries)
        {
            return false;
        }

        if (command.MaxMark != link.MaxMark || layout != link.ResultLayout)
        {
            return true;
        }

        foreach (GradeSubjectComponent used in existing.Where(c => usage.ComponentIds.Contains(c.Id)))
        {
            if (command.Components.SingleOrDefault(x => x.Id == used.Id) is not { } input
                || input.MaxMark != used.MaxMark || input.TermSequence != used.TermSequence)
            {
                return true;
            }
        }

        return false;
    }

    private static ValidationError? Validate(SetGradeSubjectScaleCommand c, out ResultLayout? layout)
    {
        List<FieldError> errors = [];
        layout = null;
        if (c.MaxMark is <= 0 or > 1000)
        {
            errors.Add(new("maxMark", "validation.out_of_range", "Between 0 and 1000."));
        }

        if (c.PassMark < 0 || c.PassMark > c.MaxMark)
        {
            errors.Add(new("passMark", "validation.out_of_range", "Between 0 and the maximum mark."));
        }

        if (c.CreditHours is < 0 or > 99)
        {
            errors.Add(new("creditHours", "validation.out_of_range", "Between 0 and 99."));
        }

        if (c.Weight is < 0 or > 1000)
        {
            errors.Add(new("weight", "validation.out_of_range", "Between 0 and 1000."));
        }

        if (c.ResultLayout is { } text)
        {
            if (Enum.TryParse(text, false, out ResultLayout parsed) && Enum.IsDefined(parsed))
            {
                layout = parsed;
            }
            else
            {
                errors.Add(new("resultLayout", "validation.invalid", "TermAverages, WeightedMarks, MasteryLevels or null."));
            }
        }

        for (int i = 0; i < c.Components.Count; i++)
        {
            ScaleComponentInput x = c.Components[i];
            if (x.TermSequence is < 1 or > GradeSubjectComponent.MaxTerms)
            {
                errors.Add(new($"components[{i}].termSequence", "validation.out_of_range", "Between 1 and 6."));
            }

            if (string.IsNullOrWhiteSpace(x.NameAr) || string.IsNullOrWhiteSpace(x.NameEn))
            {
                errors.Add(new($"components[{i}].name", "validation.required", "Both names are required."));
            }
            else if (x.NameAr.Trim().Length > GradeSubjectComponent.NameMaxLength || x.NameEn.Trim().Length > GradeSubjectComponent.NameMaxLength)
            {
                errors.Add(new($"components[{i}].name", "validation.too_long", "At most 100 characters."));
            }

            if (x.MaxMark <= 0)
            {
                errors.Add(new($"components[{i}].maxMark", "validation.out_of_range", "Above 0."));
            }
        }

        if (c.Components.Count > 0 && c.Components.Sum(x => x.MaxMark) != c.MaxMark)
        {
            errors.Add(new("components", "education.grade_subjects.components_total", "The components must add up to the maximum mark."));
        }

        return errors.Count > 0 ? new ValidationError(errors) : null;
    }
}
