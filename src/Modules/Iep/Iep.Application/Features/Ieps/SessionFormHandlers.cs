using BuildingBlocks.Messaging;
using Catalog.Contracts;
using Catalog.Contracts.SessionForms;
using Diagnosis.Contracts.EducationalDiagnoses;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>Which session forms of the catalog an IEP gets, and which can be added to it.</summary>
internal sealed class SessionFormOfferReads(
    CatalogOfferReads offers, ICatalogBasisDirectory basis, ISessionFormDirectory forms, IApprovedDiagnosisDirectory diagnoses)
{
    /// <summary>What the system attaches to a new Draft, whatever the age: the forms linked to the student's category, to their
    /// diagnoses, or to one of these disciplines. Not the standard set nor the shared default form, which are linked to nothing.</summary>
    public async Task<IReadOnlyList<PickedEntry>> LinkedAsync(Guid studentId, IReadOnlyCollection<Guid> disciplineIds, CancellationToken ct) =>
        [.. (await FittingAsync(studentId, disciplineIds, ct)).Where(f => f.IsLinked).Select(f => EntryOf(f.Form))];

    /// <summary>What a Supervisor can add, for every age, the linked ones first. The disciplines are those of the diagnosis and those
    /// offered to the student now, so the forms of someone who joins the care team later are in it.</summary>
    public async Task<IReadOnlyList<FittingSessionForm>> OfAsync(Guid studentId, Guid educationalDiagnosisId, CancellationToken ct)
    {
        ApprovedDiagnosis diagnosis = (await diagnoses.GetAsync([educationalDiagnosisId], ct)).Single();
        IEnumerable<Guid> offered = (await offers.OfAsync(studentId, CatalogDefinitions.Discipline, ct)).Select(d => d.Id);
        return [.. (await FittingAsync(studentId, [.. diagnosis.Sections.Select(s => s.Discipline.Id).Union(offered)], ct)).OrderByDescending(f => f.IsLinked)];
    }

    /// <summary>The form when it is offered now, for whatever age; null when it is not.</summary>
    public async Task<SessionForm?> PickAsync(IndividualPlan iep, Guid id, CancellationToken ct) =>
        (await offers.PickAsync(id, () => OfAsync(iep.StudentId, iep.EducationalDiagnosisId, ct), f => f.Form.Id, ct))?.Form;

    private async Task<IReadOnlyList<FittingSessionForm>> FittingAsync(Guid studentId, IReadOnlyCollection<Guid> disciplineIds, CancellationToken ct)
    {
        CatalogBasis counts = (await basis.GetAsync([studentId], ct))[studentId];
        return await forms.GetFittingAsync(counts.DiagnosisIds, counts.CategoryId, disciplineIds, ct);
    }

    public static PickedEntry EntryOf(SessionForm form) => new(form.Id, form.Code, form.NameAr, form.NameEn);
}

internal sealed class GetIepSessionFormOfferHandler(CatalogOfferReads offers, SessionFormOfferReads forms)
    : IQueryHandler<GetIepSessionFormOfferQuery, IepSessionFormOffer>
{
    public async Task<Result<IepSessionFormOffer>> HandleAsync(GetIepSessionFormOfferQuery query, CancellationToken ct = default)
    {
        Result<IepToOffer> found = await offers.FindToChangeAsync(query.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Guid student, Guid diagnosis, Guid? ageRange) = found.Value!;
        (IReadOnlyList<OfferedIepSessionForm> fitting, IReadOnlyList<OfferedIepSessionForm> others) = CatalogOfferReads.ByAge(
            await forms.OfAsync(student, diagnosis, ct), f => f.Form.AgeRanges, ageRange, ItemOf);
        return new IepSessionFormOffer(fitting, others, others.Count);
    }

    private static OfferedIepSessionForm ItemOf(FittingSessionForm f) => new(
        f.Form.Id, f.Form.Code, f.Form.NameAr, f.Form.NameEn,
        f.Form.Discipline is { } discipline ? new IepEntry(discipline.Id, discipline.Code, discipline.NameAr, discipline.NameEn) : null, f.IsLinked,
        CatalogOfferReads.ItemsOf(f.Form.AgeRanges));
}

internal sealed class AddIepSessionFormValidator : AbstractValidator<AddIepSessionFormCommand>
{
    public AddIepSessionFormValidator() => RuleFor(c => c.SessionFormId).NotNull();
}

internal sealed class AddIepSessionFormHandler(IepEditWrites edits, SessionFormOfferReads forms) : ICommandHandler<AddIepSessionFormCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddIepSessionFormCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        Guid id = command.SessionFormId!.Value;
        return iep.SessionForms.Any(f => f.SessionFormId == id) ? IepErrors.SessionFormAlreadyAdded
            : await forms.PickAsync(iep, id, ct) is { } form
                ? await edits.SaveAsync(
                    found.Value, IepHistoryKind.SessionFormAdded,
                    (i, now) => i.AddSessionForm(SessionFormOfferReads.EntryOf(form), form.VersionNumber, edits.UserId, now), ct)
                : IepErrors.SessionFormNotOffered;
    }
}

internal sealed class RemoveIepSessionFormHandler(IepEditWrites edits) : ICommandHandler<RemoveIepSessionFormCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveIepSessionFormCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error
            : found.Value!.Iep.SessionForms.SingleOrDefault(f => f.Id == command.IepSessionFormId) is { } form
                ? await edits.SaveAsync(found.Value, IepHistoryKind.SessionFormRemoved, (i, now) => i.RemoveSessionForm(form, now), ct)
                : IepErrors.SessionFormNotFound;
    }
}
