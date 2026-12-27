using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class GetIepServiceOfferHandler(IepDbContext db, IepAccess access, ServiceOfferReads offer) : IQueryHandler<GetIepServiceOfferQuery, IepServiceOffer>
{
    public async Task<Result<IepServiceOffer>> HandleAsync(GetIepServiceOfferQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (!rights.MaySuggest)
        {
            return rights.Right == IepRight.None ? IepErrors.IepNotFound : IepErrors.SuggestCareTeamOnly;
        }

        Guid? ageRange = await db.Ieps.Where(i => i.Id == query.Id).Select(i => i.AgeRangeId).SingleAsync(ct);
        return await offer.OfAsync(rights.Student!.Id, ageRange, ct);
    }
}

internal sealed class ListIepBranchStaffHandler(IepAccess access, IUserDirectory users) : IQueryHandler<ListIepBranchStaffQuery, PageResponse<IepPerson>>
{
    public async Task<Result<PageResponse<IepPerson>>> HandleAsync(ListIepBranchStaffQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (!rights.MaySuggest)
        {
            return rights.Right == IepRight.None ? IepErrors.IepNotFound : IepErrors.SuggestCareTeamOnly;
        }

        PageResponse<UserSummary> staff = await users.SearchStaffOfBranchAsync(rights.Student!.BranchId, query.Search, query.Page, query.PageSize, ct);
        return new PageResponse<IepPerson>([.. staff.Items.Select(IepServiceReads.PersonOf)], staff.Page, staff.PageSize, staff.TotalCount);
    }
}

internal sealed class ChangeStaffMedicalNoteValidator : AbstractValidator<ChangeStaffMedicalNoteCommand>
{
    public ChangeStaffMedicalNoteValidator() => RuleFor(c => c.Text).MaximumLength(Written.NoteMaxLength);
}

internal sealed class ChangeStaffMedicalNoteHandler(MedicalSupportWrites medical) : ICommandHandler<ChangeStaffMedicalNoteCommand, IepItem>
{
    public Task<Result<IepItem>> HandleAsync(ChangeStaffMedicalNoteCommand command, CancellationToken ct = default) =>
        medical.ChangeAsync(
            command.Id, command.ExpectedVersion, IepHistoryKind.StaffMedicalNoteChanged,
            m => m.ChangeStaffNote(Written.OrNull(command.Text)) is { Count: > 0 } changes ? changes : null, ct);
}

internal sealed class ChangeMedicationsValidator : AbstractValidator<ChangeMedicationsCommand>
{
    public ChangeMedicationsValidator() => RuleFor(c => c.Text).MaximumLength(Written.NoteMaxLength);
}

internal sealed class ChangeMedicationsHandler(MedicalSupportWrites medical) : ICommandHandler<ChangeMedicationsCommand, IepItem>
{
    /// <summary>The line in the history says that they changed and not to what: it has readers who may not know.</summary>
    public Task<Result<IepItem>> HandleAsync(ChangeMedicationsCommand command, CancellationToken ct = default) =>
        medical.ChangeAsync(
            command.Id, command.ExpectedVersion, IepHistoryKind.MedicationsChanged,
            m => m.ChangeMedications(Written.OrNull(command.Text)) ? [] : null, ct);
}

internal sealed class MedicalSupportWrites(IepDbContext db, IepEditWrites edits, TimeProvider clock)
{
    /// <param name="edit">Answers with what the history says of it; null when nothing changed.</param>
    public async Task<Result<IepItem>> ChangeAsync(
        Guid iepId, uint? expectedVersion, IepHistoryKind kind, Func<MedicalSupport, IReadOnlyList<IepChange>?> edit, CancellationToken ct)
    {
        Result<IepToChange> found = await edits.FindAsync(iepId, expectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        MedicalSupport? known = await db.MedicalSupport.SingleOrDefaultAsync(m => m.IepId == iepId, ct);
        MedicalSupport medical = known ?? MedicalSupport.Of(iepId);
        if (edit(medical) is not { } changes)
        {
            return await edits.ItemAsync(found.Value!, ct);
        }

        if (known is null)
        {
            db.MedicalSupport.Add(medical);
        }

        DateTimeOffset now = clock.GetUtcNow();
        found.Value!.Iep.PartChanged(now);
        return await edits.SaveAsync(found.Value, kind, changes, now, ct);
    }
}
