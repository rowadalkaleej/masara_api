using BuildingBlocks.Messaging;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.GuardianView;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Sections;

/// <summary>The items that are not on the section: those of the discipline the catalog offers, and those of the section's
/// checklists, in the version it has.</summary>
internal sealed class ListItemOptionsHandler(SectionReads sections, OfferReads offer) : IQueryHandler<ListItemOptionsQuery, IReadOnlyList<SectionItemOption>>
{
    public async Task<Result<IReadOnlyList<SectionItemOption>>> HandleAsync(ListItemOptionsQuery query, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindWithAsync(query.Id, SectionRight.EditItems, ct, withRemovedItems: true);
        if (found.IsFailure)
        {
            return found.Error;
        }

        DiagnosisSection section = found.Value!.Section;
        PickedSkillItem[] ofChecklists = [.. section.OffChecklists().Select(i => i.ToPicked())];
        HashSet<Guid> known = [.. section.CurrentItems.Select(i => i.SkillItemId), .. ofChecklists.Select(i => i.Id)];
        return Result.Success<IReadOnlyList<SectionItemOption>>(
        [
            .. (await offer.ItemsAsync(found.Value.Diagnosis.StudentId, section.DisciplineId, ct)).Where(i => !known.Contains(i.Id)).Concat(ofChecklists)
                .Select(i => new SectionItemOption(i.Id, i.NameAr, i.NameEn, i.Type.ToString(), SectionReads.NameOf(i.SkillArea))),
        ]);
    }
}

internal sealed class AddSectionItemsValidator : AbstractValidator<AddSectionItemsCommand>
{
    public AddSectionItemsValidator() => RuleFor(c => c.SkillItemIds).NotEmpty();
}

/// <summary>For whoever may edit the items of the section. A Supervisor without that permission adds what a late medical diagnosis
/// brings, and nothing else.</summary>
internal sealed class AddSectionItemsHandler(
    DiagnosisDbContext db, SectionReads sections, OfferReads offer, NewlyLinkedReads newlyLinked, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<AddSectionItemsCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(AddSectionItemsCommand command, CancellationToken ct = default)
    {
        SectionRight right = await AreNewlyLinkedAsync(command, ct) ? SectionRight.Supervise : SectionRight.EditItems;
        Result<FoundSection> found = await sections.FindToChangeAsync(command.Id, right, command.ExpectedVersion, ct, withRemovedItems: true);
        if (found.IsFailure)
        {
            return found.Error;
        }

        DiagnosisSection section = found.Value!.Section;
        HashSet<Guid> asked = [.. command.SkillItemIds!];
        if (section.CurrentItems.Any(i => asked.Contains(i.SkillItemId)))
        {
            return DiagnosisErrors.ItemAlreadyOnSection;
        }

        // Those of the checklists are on the section already as far as the catalog knows, so it deletes none of them.
        PickedSkillItem[] ofChecklists = [.. section.OffChecklists().Where(i => asked.Contains(i.SkillItemId)).Select(i => i.ToPicked())];
        asked.ExceptWith(ofChecklists.Select(i => i.Id));
        PickedSkillItem[] items =
            [.. (await offer.ItemsAsync(found.Value.Diagnosis.StudentId, section.DisciplineId, ct)).Where(i => asked.Contains(i.Id))];
        IReadOnlySet<Guid> kept = await offer.KeepAsync([.. items.Select(i => i.Id), .. items.Select(i => i.SkillArea.Id)], ct);
        if (items.Length < asked.Count || items.Any(i => !kept.Contains(i.Id) || !kept.Contains(i.SkillArea.Id)))
        {
            return DiagnosisErrors.ItemNotOffered;
        }

        Result put = section.Put([.. ofChecklists, .. items], access.UserId, clock.GetUtcNow());
        if (put.IsFailure)
        {
            return put.Error;
        }

        await db.SaveChangesAsync(ct);
        await db.RenewVersionAsync(section, ct);
        return await sections.DetailsAsync(found.Value, ct);
    }

    /// <summary>Asked only for a Supervisor whom the permission would refuse.</summary>
    private async Task<bool> AreNewlyLinkedAsync(AddSectionItemsCommand command, CancellationToken ct) =>
        await sections.FindWithAsync(command.Id, SectionRight.Supervise, ct) is { IsSuccess: true, Value: { Rights.MayEditItems: false } found }
            && await newlyLinked.AreAllAsync(found.Diagnosis, found.Section.DisciplineId, command.SkillItemIds!, ct);
}

/// <summary>Takes the item off the section. Its row stays with its answer, and with who removed it and when. The guardians are no
/// longer asked about it.</summary>
internal sealed class RemoveSectionItemHandler(DiagnosisDbContext db, SectionReads sections, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<RemoveSectionItemCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(RemoveSectionItemCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindToChangeAsync(command.Id, SectionRight.EditItems, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        DiagnosisSection section = found.Value!.Section;
        if (section.CurrentItems.SingleOrDefault(i => i.Id == command.ItemId) is not { } item)
        {
            return DiagnosisErrors.ItemNotFound;
        }

        item.Remove(access.UserId, clock.GetUtcNow());
        ParentItemsRequest? parentItems = await db.ParentItemsRequests.Include(r => r.Items)
            .SingleOrDefaultAsync(r => r.EducationalDiagnosisId == section.EducationalDiagnosisId, ct);
        bool wasAsked = parentItems?.Drop(item.Id) == true;
        await db.SaveChangesAsync(ct);
        await db.RenewVersionAsync(section, ct);
        if (wasAsked)
        {
            await db.RenewVersionAsync(parentItems!, ct);
        }

        return await sections.DetailsAsync(found.Value, ct);
    }
}
