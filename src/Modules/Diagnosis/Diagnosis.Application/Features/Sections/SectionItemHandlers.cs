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

/// <summary>The offered items of the discipline that are not on the section.</summary>
internal sealed class ListItemOptionsHandler(SectionReads sections, OfferReads offer) : IQueryHandler<ListItemOptionsQuery, IReadOnlyList<SectionItemOption>>
{
    public async Task<Result<IReadOnlyList<SectionItemOption>>> HandleAsync(ListItemOptionsQuery query, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindWithAsync(query.Id, SectionRight.EditItems, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        DiagnosisSection section = found.Value!.Section;
        var there = section.CurrentItems.Select(i => i.SkillItemId).ToHashSet();
        return Result.Success<IReadOnlyList<SectionItemOption>>(
        [
            .. (await offer.ItemsAsync(found.Value.Diagnosis.StudentId, section.DisciplineId, ct)).Where(i => !there.Contains(i.Id))
                .Select(i => new SectionItemOption(i.Id, i.NameAr, i.NameEn, i.Type.ToString(), SectionReads.NameOf(i.SkillArea))),
        ]);
    }
}

internal sealed class AddSectionItemsValidator : AbstractValidator<AddSectionItemsCommand>
{
    public AddSectionItemsValidator() => RuleFor(c => c.SkillItemIds).NotEmpty();
}

internal sealed class AddSectionItemsHandler(DiagnosisDbContext db, SectionReads sections, OfferReads offer, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<AddSectionItemsCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(AddSectionItemsCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindToChangeAsync(command.Id, SectionRight.EditItems, command.ExpectedVersion, ct);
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

        PickedSkillItem[] items =
            [.. (await offer.ItemsAsync(found.Value.Diagnosis.StudentId, section.DisciplineId, ct)).Where(i => asked.Contains(i.Id))];
        IReadOnlySet<Guid> kept = await offer.KeepAsync([.. items.Select(i => i.Id), .. items.Select(i => i.SkillArea.Id)], ct);
        if (items.Length < asked.Count || items.Any(i => !kept.Contains(i.Id) || !kept.Contains(i.SkillArea.Id)))
        {
            return DiagnosisErrors.ItemNotOffered;
        }

        section.Put(items, access.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await db.RenewVersionAsync(section, ct);
        return await sections.DetailsAsync(found.Value, ct);
    }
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
            return DiagnosisErrors.ItemNotOnSection;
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
