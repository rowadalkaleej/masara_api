using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Offer;
using Identity.Contracts.Users;
using Iep.Contracts;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;

namespace Iep.Application.Features.Ieps;

/// <summary>The optional sections of an IEP as the API shows them.</summary>
internal sealed class IepSectionReads(IUserDirectory users, IFamilyDoneMarks doneMarks)
{
    /// <param name="iep">With its parts.</param>
    /// <param name="access">The caller's, to the student of the IEP.</param>
    public async Task<IepOptionalSections> ItemAsync(IndividualPlan iep, StudentIepRights access, CancellationToken ct)
    {
        IReadOnlyList<FamilyDoneMark>? done = access.MayReadDoneMarks ? await doneMarks.GetAsync([iep.Id], ct) : null;
        IEnumerable<Guid?> named =
        [
            .. (done ?? []).Select(d => (Guid?)d.MarkedBy),
            .. iep.Behaviours.Select(b => (Guid?)b.ResponsibleId),
            .. iep.Transition?.Actions.SelectMany(a => new[] { a.ResponsibleId, a.DoneBy }) ?? [],
            .. iep.Consultations.SelectMany(c => new[] { c.AddedBy, c.CorrectedBy }),
        ];
        var people = (await users.GetManyAsync(named.OfType<Guid>().Distinct(), ct)).ToDictionary(u => u.Id, IepServiceReads.PersonOf);
        bool canEdit = access.Right == IepRight.Change && iep.IsOpen;

        return new IepOptionalSections(
            new IepBehaviourPlan(
                StateOf(IepSection.BehaviourPlan),
                [
                    .. iep.Behaviours.OrderBy(b => b.AddedAt).ThenBy(b => b.Id).Select(b => new IepBehaviourItem(
                        b.Id, b.Behaviour, b.Reason.ToString(),
                        [.. b.Strategies.OrderBy(s => s.StrategyCode, StringComparer.Ordinal).Select(s => IepReads.Entry(s.Strategy))], people[b.ResponsibleId],
                        b.Replacement, b.WhatToDo, iep.LinkedTo(b) is { } objective ? NameOf(iep, objective) : null)),
                ]),
            new IepTransitionPlan(
                StateOf(IepSection.TransitionPlan), iep.Transition?.Type.ToString(), iep.Transition?.ExpectedOn,
                [
                    .. (iep.Transition?.Actions ?? []).OrderBy(a => a.DueOn).ThenBy(a => a.Id).Select(a => new IepTransitionActionItem(
                        a.Id, a.Description, people[a.ResponsibleId], a.DueOn, a.DoneAt is not null, a.DoneAt, a.DoneBy is { } by ? people[by] : null)),
                ]),
            new IepFamilyRole(
                StateOf(IepSection.FamilyRole),
                [
                    .. iep.FamilyPractices.OrderBy(p => iep.PracticedIn(p).IsReadOnly).ThenBy(p => p.AddedAt).ThenBy(p => p.Id).Select(p => new IepFamilyPracticeItem(
                        p.Id, NameOf(iep, iep.PracticedIn(p)), new IepText(p.InstructionAr, p.InstructionEn), p.IsPrefilled)),
                ],
                iep.FamilyContactHow, iep.FamilyContactHowOften, iep.FamilyGuidance,
                done?.Select(d => new IepDoneMark(d.Id, d.ObjectiveId, d.Objective, d.Instruction, people.GetValueOrDefault(d.MarkedBy), d.MarkedAt, d.Note, d.PhotoName))
                    .ToArray()),
            new IepConsultationLog(
                StateOf(IepSection.Consultation),
                [
                    .. iep.Consultations.OrderByDescending(c => c.HeldOn).ThenByDescending(c => c.AddedAt).Select(c => new IepConsultationItem(
                        c.Id, c.HeldOn, c.Participants, c.Topic, c.Outcome, c.Notes, people[c.AddedBy], c.AddedAt, c.CorrectedBy is { } by ? people[by] : null,
                        c.CorrectedAt, iep.IsOpen && access.MayCorrect(c))),
                ],
                iep.Status == IepStatus.Active && access.MayAddConsultation));

        IepSectionState StateOf(IepSection s) => new(
            iep.StateOf(s), iep.IsShown(s), iep.IsAdded(s), iep.HasEntry(s), canEdit && !iep.IsShown(s), canEdit && RemoveIepSectionHandler.RefusalOf(iep, s) is null);
    }

    private static IepNamedObjective NameOf(IndividualPlan iep, IepObjective o) =>
        new(o.Id, new IepText(o.PerformanceAr, o.PerformanceEn), IepReads.StatusOf(iep, o), o.IsPending);
}

/// <summary>The teaching strategies of the catalog, for who picks them.</summary>
internal sealed class TeachingStrategyReads(IPickedEntryDirectory picked, IDefinitionDirectory definitions)
{
    /// <summary>The active ones among these. First kept and then read: what is active now cannot be deleted before the IEP that has it is
    /// saved.</summary>
    /// <param name="known">Those that are there already: they stay as they were picked.</param>
    public async Task<IReadOnlyList<PickedEntry>> PickAsync(IReadOnlyCollection<Guid> ids, IReadOnlyCollection<PickedEntry> known, CancellationToken ct)
    {
        Guid[] others = [.. ids.Except(known.Select(s => s.Id))];
        await picked.KeepAsync(others, ct);
        return
        [
            .. known.Where(s => ids.Contains(s.Id)),
            .. (await definitions.GetManyAsync(others, ct)).Where(d => d is { Type: CatalogDefinitions.TeachingStrategy, IsActive: true })
                .Select(d => new PickedEntry(d.Id, d.Code, d.NameAr, d.NameEn)),
        ];
    }
}
