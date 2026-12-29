using BuildingBlocks.Messaging;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.IepTemplates;
using Catalog.Contracts.Offer;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class GetIepSetUpOptionsHandler(IepDbContext db, IepAccess access, IIepTemplateDirectory catalog)
    : IQueryHandler<GetIepSetUpOptionsQuery, IepSetUpOptions>
{
    public async Task<Result<IepSetUpOptions>> HandleAsync(GetIepSetUpOptionsQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (IepAccess.RefusalOf(rights, rights.Right == IepRight.Change) is { } refusal)
        {
            return refusal;
        }

        IndividualPlan iep = await db.Ieps.AsNoTracking().SingleAsync(i => i.Id == query.Id, ct);
        IReadOnlyList<LinkedAgeRange> ranges = await catalog.GetAgeRangesAsync(ct);
        IReadOnlyList<IepTemplate> templates = await catalog.GetOfferedAsync(ct);
        return new IepSetUpOptions(
            [
                .. ranges.Select(r => new OfferedAgeRange(
                    r.Id, r.Code, r.NameAr, r.NameEn, r.StartMonths, r.EndMonths, r.StartMonths <= iep.AgeInMonths && iep.AgeInMonths < r.EndMonths)),
            ],
            [
                .. templates.Select(t => new OfferedIepTemplate(
                    t.Id, t.Code, t.NameAr, t.NameEn, t.IsStandard, t.Settings.WhenToUse is { } note ? new IepText(note.Ar, note.En) : null,
                    CatalogOfferReads.ItemsOf(t.AgeRanges), CatalogOfferReads.FitsAgeRange(t.AgeRanges, iep.AgeRangeId), ValuesOf(t.Settings))),
            ],
            StartingTemplate.Of(templates, iep.AgeRangeId).Id);
    }

    private static IepSettingsValues ValuesOf(IepTemplateSettings s) => new(
        s.Length, s.LengthMonths, s.NoticeDays, s.GraceDays, s.BehaviourPlan, s.TransitionPlan, s.FamilyRole, s.Consultation, s.SessionsWithoutImprovement,
        s.DaysWithoutSession, s.FollowUpCheckDays, new IepMasteryRule(s.MasteryRule.Sessions, s.MasteryRule.Consecutive), s.GuardianSees);
}

internal static class StartingTemplate
{
    /// <summary>The template that an IEP of this Age range starts on, by the rule of the catalog: the default of the range, else the
    /// standard template.</summary>
    /// <param name="offered">Every active template.</param>
    public static IepTemplate Of(IReadOnlyList<IepTemplate> offered, Guid? ageRangeId) =>
        offered.FirstOrDefault(t => ageRangeId is { } id && t.DefaultOf.Contains(id)) ?? offered.Single(t => t.IsStandard);
}

internal sealed class ChooseIepAgeRangeValidator : AbstractValidator<ChooseIepAgeRangeCommand>
{
    public ChooseIepAgeRangeValidator() => RuleFor(c => c.AgeRangeId).NotNull();
}

internal sealed class ChooseIepAgeRangeHandler(IepEditWrites edits, IIepTemplateDirectory catalog, IPickedEntryDirectory picked)
    : ICommandHandler<ChooseIepAgeRangeCommand, AgeRangeChosen>
{
    public async Task<Result<AgeRangeChosen>> HandleAsync(ChooseIepAgeRangeCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        // First kept and then read: what is offered now cannot be deleted before the IEP that has it is saved.
        Guid id = command.AgeRangeId!.Value;
        await picked.KeepAsync([id], ct);
        if (DraftIepWrites.AgeRangeOf((await catalog.GetAgeRangesAsync(ct)).SingleOrDefault(r => r.Id == id)) is not { } range)
        {
            return IepErrors.AgeRangeNotOffered;
        }

        IepItem iep = await edits.SaveAsync(found.Value!, IepHistoryKind.AgeRangeChosen, (i, now) => i.ChooseAgeRange(range, now), ct);
        PickedEntry starting = DraftIepWrites.TemplateOf(StartingTemplate.Of(await catalog.GetOfferedAsync(ct), id)).Entry;
        return new AgeRangeChosen(iep, iep.CanSwitchTemplate && starting.Id != iep.Template.Id ? IepReads.Entry(starting) : null);
    }
}

internal sealed class SwitchIepTemplateValidator : AbstractValidator<SwitchIepTemplateCommand>
{
    public SwitchIepTemplateValidator() => RuleFor(c => c.TemplateId).NotNull();
}

internal sealed class SwitchIepTemplateHandler(IepEditWrites edits, IIepTemplateDirectory catalog, IPickedEntryDirectory picked)
    : ICommandHandler<SwitchIepTemplateCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(SwitchIepTemplateCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct, IepErrors.TemplateOnDraftOnly);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Guid id = command.TemplateId!.Value;
        await picked.KeepAsync([id], ct);
        return (await catalog.GetOfferedAsync(ct)).SingleOrDefault(t => t.Id == id) is { } template
            ? await edits.SaveAsync(
                found.Value!, IepHistoryKind.TemplateSwitched, (i, now) => i.SwitchTemplate(DraftIepWrites.TemplateOf(template), now), ct)
            : IepErrors.TemplateNotOffered;
    }
}

internal sealed class StartIepHandler(IepEditWrites edits, TimeProvider clock) : ICommandHandler<StartIepCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(StartIepCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct, IepErrors.StartOnDraftOnly);
        if (found.IsFailure)
        {
            return found.Error;
        }

        DateTimeOffset now = clock.GetUtcNow();
        return found.Value!.Iep.Start(edits.UserId, now)
            ? await edits.SaveAsync(found.Value, IepHistoryKind.SetUp, [], now, ct)
            : await edits.ItemAsync(found.Value, ct);
    }
}
