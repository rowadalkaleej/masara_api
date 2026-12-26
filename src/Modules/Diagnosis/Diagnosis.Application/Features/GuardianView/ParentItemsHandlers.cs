using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Catalog.Contracts.Rating;
using Diagnosis.Application.Features.EducationalDiagnoses;
using Diagnosis.Application.Features.Sections;
using Diagnosis.Contracts;
using Diagnosis.Contracts.GuardianView;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.GuardianView;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.GuardianView;

/// <summary>A skill item that is on a section now, with what is kept of it as a parent item: null when it was never
/// chosen.</summary>
/// <param name="IsHidden">The section or the diagnosis is hidden from the guardians.</param>
internal sealed record ItemToAsk(DiagnosisSection Section, SectionSkillItem Item, ParentItem? Kept, bool IsHidden)
{
    public bool IsChosen => Kept?.IsChosen == true;

    /// <summary>Hiding wins over the choice, which stays.</summary>
    public bool IsAsked => IsChosen && !IsHidden;
}

/// <summary>The parent items of an educational diagnosis. Only an item that is on a section now is asked.</summary>
/// <param name="Request">Null until something was chosen.</param>
/// <param name="Items">In the order of the sections and their items.</param>
internal sealed record FoundParentItems(ParentItemsRequest? Request, IReadOnlyList<ItemToAsk> Items)
{
    public bool IsOn => Items.Any(i => i.IsChosen);

    /// <summary>For the guardians they are on only with an item that is not hidden from them.</summary>
    public bool IsOnForGuardian => Items.Any(i => i.IsAsked);

    public uint Version => Request?.Version ?? 0;
}

internal sealed class ParentItemsReads(DiagnosisDbContext db, PeopleReads people, IQueryHandler<GetRatingScaleQuery, RatingScale> ratingScale)
{
    /// <summary>Tracked, for a change of the answers.</summary>
    public async Task<FoundParentItems> OfAsync(Guid educationalDiagnosisId, CancellationToken ct)
    {
        ParentItemsRequest? request = await db.ParentItemsRequests.Include(r => r.Items)
            .SingleOrDefaultAsync(r => r.EducationalDiagnosisId == educationalDiagnosisId, ct);
        Dictionary<Guid, ParentItem> kept = request?.Items.ToDictionary(i => i.SectionItemId) ?? [];
        IQueryable<DiagnosisSection> notHidden = db.SectionsNotHidden();
        var rows = await db.Sections.AsNoTracking().Where(s => s.EducationalDiagnosisId == educationalDiagnosisId)
            .Join(db.SectionItems.AsNoTracking().Where(i => i.RemovedAt == null), s => s.Id, i => i.SectionId,
                (s, i) => new { Section = s, Item = i, IsHidden = !notHidden.Any(n => n.Id == s.Id) })
            .OrderBy(r => r.Section.PickedAt).ThenBy(r => r.Section.Id).ThenBy(r => r.Item.Position).ToListAsync(ct);
        return new FoundParentItems(request, rows.ConvertAll(r => new ItemToAsk(r.Section, r.Item, kept.GetValueOrDefault(r.Item.Id), r.IsHidden)));
    }

    /// <summary>For a change: the changes of a diagnosis run one after the other from here to the end of the command, so it is
    /// not closed meanwhile.</summary>
    public async Task<Result<FoundParentItems>> OfOpenAsync(EducationalDiagnosis diagnosis, CancellationToken ct)
    {
        await db.LockDiagnosisAsync(diagnosis.Id, ct);
        await db.Entry(diagnosis).ReloadAsync(ct);
        return diagnosis.IsOpen ? await OfAsync(diagnosis.Id, ct) : DiagnosisErrors.ParentItemsClosed;
    }

    public async Task<ParentItems> ForStaffAsync(FoundDiagnosis found, CancellationToken ct)
    {
        FoundParentItems items = await OfAsync(found.Diagnosis.Id, ct);
        bool canChoose = found.May == StudentAccess.Change && found.Diagnosis.IsOpen;
        Guid? askedBy = items.IsOn ? items.Request!.ChosenBy : null;
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(items.Items.Select(i => i.Kept?.AnsweredBy).Append(askedBy), ct);
        return new ParentItems(
            items.IsOn, canChoose, askedBy is { } by ? actors[by] : null, items.IsOn ? items.Request!.ChosenAt : null,
            [
                .. items.Items.Where(i => canChoose || i.IsChosen || i.Kept?.AnsweredBy is not null).Select(i => new ParentItemEntry(
                    i.Item.Id, i.Section.Id, SectionReads.DisciplineOf(i.Section), i.Item.NameAr, i.Item.NameEn, i.Item.Type.ToString(),
                    SectionReads.UnitOf(i.Item), i.IsChosen,
                    i.Kept is { AnsweredBy: { } answeredBy } a
                        ? new ParentAnswer(a.Rating, a.Value, a.YesNo?.ToString(), a.Note, actors[answeredBy], a.AnsweredAt!.Value) : null)),
            ],
            items.Version);
    }

    public async Task<AskedParentItems> ForGuardianAsync(Guid educationalDiagnosisId, FoundParentItems items, CancellationToken ct) => new(
        educationalDiagnosisId,
        [
            .. items.Items.Where(i => i.IsAsked).Select(i => new AskedParentItem(
                i.Item.Id, i.Item.NameAr, i.Item.NameEn, i.Item.Type.ToString(), SectionReads.UnitOf(i.Item), i.Kept!.Rating, i.Kept.Value,
                i.Kept.YesNo?.ToString(), i.Kept.Note)),
        ],
        [.. (await ratingScale.HandleAsync(new GetRatingScaleQuery(), ct)).Value!.Meanings.Select(m => new SectionRatingMeaning(m.From, m.To, m.NameAr, m.NameEn))],
        items.Version);
}

internal sealed class GetParentItemsHandler(EducationalDiagnosisReads diagnoses, ParentItemsReads reads) : IQueryHandler<GetParentItemsQuery, ParentItems>
{
    public async Task<Result<ParentItems>> HandleAsync(GetParentItemsQuery query, CancellationToken ct = default)
    {
        Result<FoundDiagnosis> found = await diagnoses.FindAsync(query.EducationalDiagnosisId, ct);
        return found.IsFailure ? found.Error : await reads.ForStaffAsync(found.Value!, ct);
    }
}

internal sealed class ChooseParentItemsValidator : AbstractValidator<ChooseParentItemsCommand>
{
    public ChooseParentItemsValidator() => RuleFor(c => c.ItemIds).NotNull();
}

/// <summary>Nobody is told: the guardians see it on their home page.</summary>
internal sealed class ChooseParentItemsHandler(
    DiagnosisDbContext db, EducationalDiagnosisReads diagnoses, ParentItemsReads reads, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<ChooseParentItemsCommand, ParentItems>
{
    public async Task<Result<ParentItems>> HandleAsync(ChooseParentItemsCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found =
            await diagnoses.FindAsSupervisorAsync(command.EducationalDiagnosisId, DiagnosisErrors.ParentItemsSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        EducationalDiagnosis diagnosis = found.Value!;
        Result<FoundParentItems> open = await reads.OfOpenAsync(diagnosis, ct);
        if (open.IsFailure)
        {
            return open.Error;
        }

        FoundParentItems items = open.Value!;
        if (command.ExpectedVersion is { } expected && expected != items.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        HashSet<Guid> chosen = [.. command.ItemIds!];
        if (!chosen.IsSubsetOf(items.Items.Select(i => i.Item.Id)))
        {
            return DiagnosisErrors.ParentItemNotInDiagnosis;
        }

        ParentItemsRequest? request = items.Request;
        if (request is null && chosen.Count > 0)
        {
            request = ParentItemsRequest.For(diagnosis.Id);
            db.ParentItemsRequests.Add(request);
        }

        request?.Choose(chosen, access.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await reads.ForStaffAsync(new FoundDiagnosis(diagnosis, StudentAccess.Change), ct);
    }
}

internal sealed class ListAskedParentItemsHandler(DiagnosisDbContext db, DiagnosisAccess access, ParentItemsReads reads)
    : IQueryHandler<ListAskedParentItemsQuery, IReadOnlyList<AskedParentItems>>
{
    public async Task<Result<IReadOnlyList<AskedParentItems>>> HandleAsync(ListAskedParentItemsQuery query, CancellationToken ct = default)
    {
        if (!await access.IsOwnChildAsync(query.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        // A student has at most one open diagnosis.
        List<AskedParentItems> asked = [];
        foreach (Guid id in await db.OpenEducationalDiagnoses.Where(d => d.StudentId == query.StudentId).Select(d => d.Id).ToListAsync(ct))
        {
            FoundParentItems items = await reads.OfAsync(id, ct);
            if (items.IsOnForGuardian)
            {
                asked.Add(await reads.ForGuardianAsync(id, items, ct));
            }
        }

        return asked;
    }
}

internal sealed class AnswerParentItemsValidator : AbstractValidator<AnswerParentItemsCommand>
{
    public AnswerParentItemsValidator()
    {
        RuleFor(c => c.Answers).NotNull();
        RuleFor(c => c.Answers).Must(OncePerItem).WithErrorCode(ValidationErrorCodes.Invalid).WithMessage("Answer each item once.");
        RuleForEach(c => c.Answers).NotNull().SetValidator(new AnswerValidator());
    }

    private static bool OncePerItem(IReadOnlyList<ParentAnswerInput>? answers)
    {
        Guid[] items = [.. (answers ?? []).Select(a => a?.ItemId).OfType<Guid>()];
        return items.Distinct().Count() == items.Length;
    }

    private sealed class AnswerValidator : AbstractValidator<ParentAnswerInput>
    {
        public AnswerValidator()
        {
            RuleFor(a => a.ItemId).NotEmpty();
            RuleFor(a => a.Answer).Must(a => a is null or nameof(YesNoAnswer.Yes) or nameof(YesNoAnswer.No)).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(a => a.Note).MaximumLength(DiagnosisSection.NoteMaxLength);
        }
    }
}

/// <summary>Saves what a guardian sent, all of it or nothing.</summary>
internal sealed class AnswerParentItemsHandler(DiagnosisDbContext db, DiagnosisAccess access, ParentItemsReads reads, TimeProvider clock)
    : ICommandHandler<AnswerParentItemsCommand, AskedParentItems>
{
    public async Task<Result<AskedParentItems>> HandleAsync(AnswerParentItemsCommand command, CancellationToken ct = default)
    {
        if (!await access.IsOwnChildAsync(command.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await db.EducationalDiagnoses.SingleOrDefaultAsync(d => d.Id == command.EducationalDiagnosisId && d.StudentId == command.StudentId, ct)
            is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        Result<FoundParentItems> open = await reads.OfOpenAsync(diagnosis, ct);
        if (open.IsFailure)
        {
            return open.Error;
        }

        FoundParentItems items = open.Value!;
        if (!items.IsOnForGuardian)
        {
            return DiagnosisErrors.ParentItemsOff;
        }

        if (command.ExpectedVersion is { } expected && expected != items.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        var asked = items.Items.Where(i => i.IsAsked).ToDictionary(i => i.Item.Id);
        DateTimeOffset now = clock.GetUtcNow();
        foreach (ParentAnswerInput sent in command.Answers!)
        {
            if (!asked.TryGetValue(sent.ItemId!.Value, out ItemToAsk? item))
            {
                return DiagnosisErrors.ParentItemNotAsked;
            }

            YesNoAnswer? yesNo = sent.Answer is { } name ? Enum.Parse<YesNoAnswer>(name) : null;
            Result answered = item.Kept!.Answer(item.Item.Type, sent.Rating, sent.Value, yesNo, sent.Note, access.UserId, now);
            if (answered.IsFailure)
            {
                return answered.Error;
            }
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
            await db.RenewVersionAsync(items.Request!, ct);
        }

        return await reads.ForGuardianAsync(diagnosis.Id, items, ct);
    }
}

internal sealed class ListChildrenToAnswerForHandler(DiagnosisDbContext db, DiagnosisAccess access)
    : IQueryHandler<ListChildrenToAnswerForQuery, IReadOnlyList<ChildToAnswerFor>>
{
    public async Task<Result<IReadOnlyList<ChildToAnswerFor>>> HandleAsync(ListChildrenToAnswerForQuery query, CancellationToken ct = default)
    {
        Guid[] children = [.. await access.OwnChildrenAsync(ct)];
        IQueryable<DiagnosisSection> notHidden = db.SectionsNotHidden();
        return await db.ParentItems
            .Where(i => i.IsChosen && i.AnsweredBy == null
                && db.SectionItems.Any(s => s.Id == i.SectionItemId && s.RemovedAt == null && notHidden.Any(n => n.Id == s.SectionId)))
            .Join(db.OpenEducationalDiagnoses.Where(d => children.Contains(d.StudentId)), i => i.EducationalDiagnosisId, d => d.Id, (_, d) => d.StudentId)
            .GroupBy(student => student).OrderBy(g => g.Key).Select(g => new ChildToAnswerFor(g.Key, g.Count())).ToListAsync(ct);
    }
}
