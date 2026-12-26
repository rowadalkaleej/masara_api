using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Catalog.Contracts.Checklists;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Sections;

/// <summary>The checklists a section can take, and what they hold. Being of the section's discipline is what offers a
/// checklist: none is in the standard set or linked to a medical diagnosis.</summary>
internal sealed class ChecklistOfferReads(
    DiagnosisDbContext db, IChecklistDirectory checklists, IQueryHandler<GetChecklistVersionQuery, ChecklistVersionDetails> versions)
{
    /// <summary>Those that are not on the section, each in the version the section would take: the one the educational
    /// diagnosis has already in another section, or else the current one.</summary>
    public async Task<IReadOnlyList<SectionChecklistOption>> OptionsAsync(DiagnosisSection section, CancellationToken ct)
    {
        Dictionary<Guid, int> started = await db.SectionChecklists
            .Where(c => db.Sections.Any(s => s.Id == c.SectionId && s.EducationalDiagnosisId == section.EducationalDiagnosisId))
            .Select(c => new { c.ChecklistId, c.VersionNumber }).Distinct().ToDictionaryAsync(c => c.ChecklistId, c => c.VersionNumber, ct);
        List<SectionChecklistOption> options = [];
        foreach (CurrentChecklist current in await checklists.GetActiveAsync(section.DisciplineId, ct))
        {
            if (section.Checklists.Any(c => c.ChecklistId == current.Id))
            {
                continue;
            }

            if (started.TryGetValue(current.Id, out int number) && number != current.Number)
            {
                ChecklistVersionDetails kept = await VersionAsync(current.Id, number, ct);
                options.Add(new SectionChecklistOption(kept.ChecklistId, kept.NameAr, kept.NameEn, kept.Number, kept.Sections.Sum(s => s.Items.Count)));
            }
            else
            {
                options.Add(new SectionChecklistOption(current.Id, current.NameAr, current.NameEn, current.Number, current.ItemCount));
            }
        }

        return options;
    }

    /// <summary>The checklists on these sections that the catalog has in a newer version, still for the discipline of one of
    /// them.</summary>
    public async Task<IReadOnlyDictionary<Guid, SectionChecklistOption>> NewerAsync(IReadOnlyCollection<DiagnosisSection> sections, CancellationToken ct)
    {
        var used = sections.SelectMany(s => s.Checklists).DistinctBy(c => c.ChecklistId).ToDictionary(c => c.ChecklistId, c => c.VersionNumber);
        Dictionary<Guid, SectionChecklistOption> newer = [];
        foreach (Guid discipline in sections.Where(s => s.Checklists.Count > 0).Select(s => s.DisciplineId).Distinct())
        {
            foreach (CurrentChecklist current in await checklists.GetActiveAsync(discipline, ct))
            {
                if (used.TryGetValue(current.Id, out int number) && current.Number > number)
                {
                    newer.Add(current.Id, new SectionChecklistOption(current.Id, current.NameAr, current.NameEn, current.Number, current.ItemCount));
                }
            }
        }

        return newer;
    }

    public async Task<PickedChecklist> ReadAsync(SectionChecklistOption option, CancellationToken ct)
    {
        ChecklistVersionDetails version = await VersionAsync(option.ChecklistId, option.VersionNumber, ct);
        return new PickedChecklist(version.ChecklistId, version.NameAr, version.NameEn, version.Number,
            [.. version.Sections.SelectMany(s => s.Items, (s, i) => new PickedChecklistItem(s.Name.Ar!, s.Name.En!, ToItem(i)))]);
    }

    private async Task<ChecklistVersionDetails> VersionAsync(Guid checklistId, int number, CancellationToken ct)
    {
        Result<ChecklistVersionDetails> version = await versions.HandleAsync(new GetChecklistVersionQuery(checklistId, number), ct);

        // The catalog keeps every version, and deletes no checklist that is on a section.
        return version.IsSuccess ? version.Value! : throw new InvalidOperationException($"No version {number} of checklist {checklistId}: {version.Error.Code}");
    }

    private static PickedSkillItem ToItem(ChecklistItem item)
    {
        SkillItemType type = Enum.Parse<SkillItemType>(item.Type);
        return new PickedSkillItem(
            item.Id, item.Name.Ar!, item.Name.En!, type,
            type == SkillItemType.Quantity ? new QuantityMeasure(item.Unit?.Ar, item.Unit?.En, item.Target!.Value, Enum.Parse<QuantityDirection>(item.Direction!)) : null,
            new PickedEntry(item.SkillArea.Id, item.SkillArea.Code, item.SkillArea.NameAr, item.SkillArea.NameEn), item.AgeFromMonths, item.AgeToMonths);
    }
}

internal sealed class ListChecklistOptionsHandler(SectionReads sections, ChecklistOfferReads offer)
    : IQueryHandler<ListChecklistOptionsQuery, IReadOnlyList<SectionChecklistOption>>
{
    public async Task<Result<IReadOnlyList<SectionChecklistOption>>> HandleAsync(ListChecklistOptionsQuery query, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindWithAsync(query.Id, SectionRight.Fill, ct);
        return found.IsFailure ? found.Error : Result.Success(await offer.OptionsAsync(found.Value!.Section, ct));
    }
}

internal sealed class AddSectionChecklistValidator : AbstractValidator<AddSectionChecklistCommand>
{
    public AddSectionChecklistValidator() => RuleFor(c => c.ChecklistId).NotEmpty();
}

/// <summary>Puts a checklist on the section, for whoever may fill it: the permission to edit the items is about single
/// ones. The catalog is told, so that this version never changes from then on.</summary>
internal sealed class AddSectionChecklistHandler(
    DiagnosisDbContext db, SectionReads sections, ChecklistOfferReads checklists, OfferReads offer, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<AddSectionChecklistCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(AddSectionChecklistCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindToChangeAsync(command.Id, SectionRight.Fill, command.ExpectedVersion, ct, withRemovedItems: true);
        if (found.IsFailure)
        {
            return found.Error;
        }

        DiagnosisSection section = found.Value!.Section;
        Guid checklistId = command.ChecklistId!.Value;
        if (section.Checklists.Any(c => c.ChecklistId == checklistId))
        {
            return DiagnosisErrors.ChecklistAlreadyAdded;
        }

        // Before it is read: until this is saved, nobody edits the checklist or loads a new version of it.
        await offer.KeepAsync([checklistId], ct);
        if ((await checklists.OptionsAsync(section, ct)).SingleOrDefault(o => o.ChecklistId == checklistId) is not { } option)
        {
            return DiagnosisErrors.ChecklistNotOffered;
        }

        PickedChecklist checklist = await checklists.ReadAsync(option, ct);

        // An earlier version can name a skill area that is gone since. Its items still come, with the name it had.
        await offer.KeepAsync([.. checklist.Items.Select(i => i.Item.Id), .. checklist.Items.Select(i => i.Item.SkillArea.Id)], ct);
        DateTimeOffset now = clock.GetUtcNow();
        section.Put(checklist, access.UserId, now);
        db.Outbox().Enqueue(new DiagnosisStartedWithChecklist(Guid.CreateVersion7(), now, checklist.Id, checklist.VersionNumber));
        await db.SaveChangesAsync(ct);
        await db.RenewVersionAsync(section, ct);
        return await sections.DetailsAsync(found.Value, ct);
    }
}
