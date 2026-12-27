using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Catalog.Contracts;
using Catalog.Contracts.Offer;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class GetIepAccommodationOfferHandler(CatalogOfferReads offers) : IQueryHandler<GetIepAccommodationOfferQuery, IepAccommodationOffer>
{
    public async Task<Result<IepAccommodationOffer>> HandleAsync(GetIepAccommodationOfferQuery query, CancellationToken ct = default)
    {
        Result<IepToOffer> found = await offers.FindToSuggestAsync(query.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IReadOnlyList<OfferedIepAccommodation> fitting, IReadOnlyList<OfferedIepAccommodation> others) = CatalogOfferReads.ByAge(
            await offers.OfAsync(found.Value!.StudentId, CatalogDefinitions.Accommodation, ct), e => e.AgeRanges, found.Value.AgeRangeId, ItemOf);
        return new IepAccommodationOffer(fitting, others, others.Count);
    }

    private static OfferedIepAccommodation ItemOf(OfferedEntry e) =>
        new(e.Id, e.Code, e.NameAr, e.NameEn, AccommodationWrites.TypeOf(e).ToString(), e.IsLinked, CatalogOfferReads.ItemsOf(e.AgeRanges));
}

internal abstract class AccommodationValidator<T> : AbstractValidator<T>
    where T : IAccommodationValues
{
    protected AccommodationValidator()
    {
        RuleFor(c => c.ForAllSubjects).NotNull();
        RuleFor(c => c.SubjectIds).NotEmpty().When(c => c.ForAllSubjects == false);
        RuleFor(c => c.SubjectIds).Must(s => s is null or { Count: 0 }).When(c => c.ForAllSubjects == true).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleFor(c => c.Note).MaximumLength(IepAccommodation.NoteMaxLength);
    }
}

internal abstract class NewAccommodationValidator<T> : AccommodationValidator<T>
    where T : INewAccommodationValues
{
    protected NewAccommodationValidator() => RuleFor(c => c.AccommodationId).NotNull();
}

/// <summary>What the accommodations do, whether a Supervisor adds one or approves a suggested one.</summary>
internal sealed class AccommodationWrites(
    IepDbContext db, IepEditWrites edits, CatalogOfferReads offers, IDefinitionDirectory definitions, TimeProvider clock)
{
    /// <summary>Not one that was only suggested.</summary>
    public async Task<Result<PartToChange<IepAccommodation>>> FindAsync(Guid iepId, Guid id, uint? expectedVersion, CancellationToken ct)
    {
        Result<IepToChange> found = await edits.FindAsync(iepId, expectedVersion, ct);
        return found.IsFailure ? found.Error
            : await db.Accommodations.Include(a => a.Subjects).SingleOrDefaultAsync(a => a.Id == id && a.IepId == iepId && a.AddedAt != null, ct) is { } accommodation
                ? new PartToChange<IepAccommodation>(found.Value!, accommodation)
                : IepErrors.AccommodationNotFound;
    }

    /// <summary>What a new or a suggested one becomes. The IEP has an entry once.</summary>
    public async Task<Result<AccommodationTerms>> TermsAsync(IepToChange edit, INewAccommodationValues values, CancellationToken ct)
    {
        Guid id = values.AccommodationId!.Value;
        if (await IsAddedAsync(edit.Iep.Id, id, ct))
        {
            return IepErrors.AccommodationAlreadyAdded;
        }

        return await offers.PickAsync(edit.Iep.StudentId, CatalogDefinitions.Accommodation, id, ct) is { } entry
            ? await TermsAsync(new PickedEntry(entry.Id, entry.Code, entry.NameAr, entry.NameEn), TypeOf(entry), values, [], ct)
            : IepErrors.AccommodationNotOffered;
    }

    /// <summary>What one of the IEP becomes. It stays the same entry.</summary>
    public Task<Result<AccommodationTerms>> TermsAsync(IepAccommodation current, IAccommodationValues values, CancellationToken ct) =>
        TermsAsync(current.Entry, current.Type, values, [.. current.Subjects.Select(s => s.Subject)], ct);

    /// <summary>Makes a new one, or the one that was suggested, part of the IEP.</summary>
    public Task<IepItem> AddAsync(IepToChange edit, IepAccommodation accommodation, CancellationToken ct) =>
        SaveAsync(edit, IepHistoryKind.AccommodationAdded, accommodation.Add(edits.UserId, clock.GetUtcNow()), ct);

    /// <summary>Somebody can have added the same entry while it waited.</summary>
    public async Task<Result<IepItem>> AddSuggestedAsync(IepToChange edit, Guid suggestionId, CancellationToken ct)
    {
        IepAccommodation suggested = await db.Accommodations.Include(a => a.Subjects).SingleAsync(a => a.SuggestionId == suggestionId, ct);
        return await IsAddedAsync(edit.Iep.Id, suggested.AccommodationId, ct) ? IepErrors.AccommodationAlreadyAdded : await AddAsync(edit, suggested, ct);
    }

    public Task<IepItem> SaveAsync(IepToChange edit, IepHistoryKind kind, IReadOnlyList<IepChange> changes, CancellationToken ct) =>
        edits.SaveAsync(
            edit, kind, changes,
            now => new IepAccommodationsChanged(
                Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, edits.UserId, IsActive: edit.Iep.Status == IepStatus.Active), ct);

    public static AccommodationType TypeOf(OfferedEntry entry) =>
        Enum.Parse<AccommodationType>(entry.Attributes.GetProperty(CatalogAttributes.Type).GetString()!);

    private Task<bool> IsAddedAsync(Guid iepId, Guid accommodationId, CancellationToken ct) =>
        db.Accommodations.AnyAsync(a => a.IepId == iepId && a.AccommodationId == accommodationId && a.AddedAt != null, ct);

    /// <param name="known">The subjects it has: they stay as they were picked. Another one has to be active.</param>
    private async Task<Result<AccommodationTerms>> TermsAsync(
        PickedEntry entry, AccommodationType type, IAccommodationValues values, IReadOnlyList<PickedEntry> known, CancellationToken ct)
    {
        Guid[] asked = [.. (values.SubjectIds ?? []).Distinct()];
        PickedEntry[] subjects =
        [
            .. known.Where(s => asked.Contains(s.Id)),
            .. (await definitions.GetManyAsync(asked.Except(known.Select(s => s.Id)), ct))
                .Where(d => d is { Type: CatalogDefinitions.EducationSubject, IsActive: true }).Select(d => new PickedEntry(d.Id, d.Code, d.NameAr, d.NameEn)),
        ];
        return subjects.Length == asked.Length
            ? new AccommodationTerms(entry, type, subjects, Written.OrNull(values.Note))
            : IepErrors.AccommodationSubjectNotOffered;
    }
}

internal sealed class AddIepAccommodationValidator : NewAccommodationValidator<AddIepAccommodationCommand>;

internal sealed class AddIepAccommodationHandler(IepDbContext db, IepEditWrites edits, AccommodationWrites accommodations)
    : ICommandHandler<AddIepAccommodationCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddIepAccommodationCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        Result<AccommodationTerms> terms = found.IsFailure ? found.Error : await accommodations.TermsAsync(found.Value!, command, ct);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        var accommodation = IepAccommodation.Of(command.Id, terms.Value!, suggestionId: null);
        db.Accommodations.Add(accommodation);
        return await accommodations.AddAsync(found.Value!, accommodation, ct);
    }
}

internal sealed class ChangeIepAccommodationValidator : AccommodationValidator<ChangeIepAccommodationCommand>;

internal sealed class ChangeIepAccommodationHandler(AccommodationWrites accommodations, TimeProvider clock)
    : ICommandHandler<ChangeIepAccommodationCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeIepAccommodationCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<IepAccommodation>> found = await accommodations.FindAsync(command.Id, command.IepAccommodationId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, IepAccommodation accommodation) = found.Value!;
        Result<AccommodationTerms> terms = await accommodations.TermsAsync(accommodation, command, ct);
        return terms.IsFailure
            ? terms.Error
            : await accommodations.SaveAsync(edit, IepHistoryKind.AccommodationChanged, accommodation.Change(terms.Value!, clock.GetUtcNow()), ct);
    }
}

internal sealed class RemoveIepAccommodationHandler(IepDbContext db, AccommodationWrites accommodations)
    : ICommandHandler<RemoveIepAccommodationCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveIepAccommodationCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<IepAccommodation>> found = await accommodations.FindAsync(command.Id, command.IepAccommodationId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, IepAccommodation accommodation) = found.Value!;
        db.Accommodations.Remove(accommodation);
        return await accommodations.SaveAsync(edit, IepHistoryKind.AccommodationRemoved, accommodation.Removal(), ct);
    }
}

internal sealed class SuggestIepAccommodationValidator : NewAccommodationValidator<SuggestIepAccommodationCommand>;

internal sealed class SuggestIepAccommodationHandler(
    IepDbContext db, IepEditWrites edits, SuggestionWrites suggestions, AccommodationWrites accommodations)
    : ICommandHandler<SuggestIepAccommodationCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(SuggestIepAccommodationCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindToSuggestAsync(command.Id, command.ExpectedVersion, ct);
        Result<AccommodationTerms> terms = found.IsFailure ? found.Error : await accommodations.TermsAsync(found.Value!, command, ct);
        return terms.IsFailure
            ? terms.Error
            : await suggestions.SuggestAsync(
                found.Value!, SuggestionKind.Accommodation, suggestion => db.Accommodations.Add(IepAccommodation.Of(command.Id, terms.Value!, suggestion)), ct);
    }
}
