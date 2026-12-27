using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>An optional section of an IEP. The names are stored and sent.</summary>
internal enum IepSection
{
    BehaviourPlan,
    TransitionPlan,
    FamilyRole,
    Consultation,
}

/// <summary>The optional sections of an IEP.</summary>
internal sealed partial class IndividualPlan
{
    /// <summary>The state of a section, as the catalog calls it, that shows it only once somebody adds it.</summary>
    public const string Hidden = "Hidden";

    private readonly List<IepBehaviour> behaviours = [];
    private readonly List<IepFamilyPractice> familyPractices = [];
    private readonly List<IepConsultation> consultations = [];

    /// <summary>Changed since they were last taken.</summary>
    private readonly HashSet<IepSection> changedSections = [];

    /// <summary>The names of the sections that a Supervisor added. They are apart from the settings, so another template takes none of them
    /// away and can still require one.</summary>
    public IReadOnlyList<string> AddedSections { get; private set; } = [];

    // The family role beside its practices, as on FamilyContact.
    [AuditIgnore]
    public string? FamilyContactHow { get; private set; }

    [AuditIgnore]
    public string? FamilyContactHowOften { get; private set; }

    [AuditIgnore]
    public string? FamilyGuidance { get; private set; }

    public IReadOnlyList<IepBehaviour> Behaviours => behaviours;

    /// <summary>The transition plan; null while there is none.</summary>
    public IepTransition? Transition { get; private set; }
    public IReadOnlyList<IepFamilyPractice> FamilyPractices => familyPractices;
    public IReadOnlyList<IepConsultation> Consultations => consultations;

    public FamilyContact FamilyContact => new(FamilyContactHow, FamilyContactHowOften, FamilyGuidance);

    /// <summary>What the settings say: <c>Hidden</c>, <c>Shown</c> or <c>Required</c>.</summary>
    public string StateOf(IepSection section) => section switch
    {
        IepSection.BehaviourPlan => BehaviourPlan,
        IepSection.TransitionPlan => TransitionPlan,
        IepSection.FamilyRole => FamilyRole,
        IepSection.Consultation => Consultation,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null),
    };

    /// <summary>Whether the section is on the IEP: the settings show it, a Supervisor added it, or somebody wrote in it. The last keeps
    /// what was written in sight, whatever becomes of the settings.</summary>
    public bool IsShown(IepSection section) => StateOf(section) != Hidden || IsAdded(section) || IsWritten(section);

    public bool IsAdded(IepSection section) => AddedSections.Contains(section.ToString());

    /// <summary>Whether a section on the IEP has at least one entry, which is what "required before activation" asks for: a target
    /// behaviour, the transition plan itself, an objective to practise at home, also a pre-filled one, or a consultation.</summary>
    public bool HasEntry(IepSection section) => section == IepSection.FamilyRole ? familyPractices.Count > 0 : IsWritten(section);

    /// <summary>What the catalog filled in by itself is not somebody's writing.</summary>
    public bool IsWritten(IepSection section) => section switch
    {
        IepSection.BehaviourPlan => behaviours.Count > 0,
        IepSection.TransitionPlan => Transition is not null,
        IepSection.FamilyRole => familyPractices.Any(p => !p.IsPrefilled) || FamilyContact != new FamilyContact(null, null, null),
        IepSection.Consultation => consultations.Count > 0,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null),
    };

    /// <summary>Those that changed since the last call, without the consultation, which nobody outside the staff sees.</summary>
    public IReadOnlyList<IepSection> TakeChangedSections()
    {
        IepSection[] changed = [.. changedSections.Where(s => s != IepSection.Consultation).Order()];
        changedSections.Clear();
        return changed;
    }

    /// <summary>A Supervisor adds a hidden section. Nothing changes when it is on the IEP already.</summary>
    public IReadOnlyList<IepChange> AddSection(IepSection section, DateTimeOffset now)
    {
        if (IsShown(section))
        {
            return [];
        }

        AddedSections = [.. AddedSections, section.ToString()];
        return ChangedIn(section, [new IepChange("section", null, IepValue.Of(section.ToString())), .. SettleFamilyRole(now)], now);
    }

    /// <summary>Hides a section again that a Supervisor added and nobody wrote in.</summary>
    public IReadOnlyList<IepChange> RemoveSection(IepSection section, DateTimeOffset now)
    {
        AddedSections = [.. AddedSections.Where(s => s != section.ToString())];
        return ChangedIn(section, [new IepChange("section", IepValue.Of(section.ToString()), null), .. SettleFamilyRole(now)], now);
    }

    // ---- behaviour plan

    /// <param name="responsible">Who is responsible, as the history shows them.</param>
    public IReadOnlyList<IepChange> AddBehaviour(BehaviourTerms terms, IepValue responsible, DateTimeOffset now)
    {
        var behaviour = IepBehaviour.Of(Id, terms, now);
        behaviours.Add(behaviour);
        return ChangedIn(IepSection.BehaviourPlan, ServiceValue.Added(behaviour.Values(responsible, terms.Objective), behaviour.Name), now);
    }

    /// <param name="before">Who is responsible until now.</param>
    /// <param name="after">Who is from now on.</param>
    public IReadOnlyList<IepChange> ChangeBehaviour(IepBehaviour behaviour, BehaviourTerms terms, IepValue before, IepValue after, DateTimeOffset now)
    {
        (ServiceValue[] old, IepValue name) = (behaviour.Values(before, LinkedTo(behaviour)), behaviour.Name);
        behaviour.Take(terms);
        return ChangedIn(IepSection.BehaviourPlan, ServiceValue.Changed(old, behaviour.Values(after, terms.Objective), name), now);
    }

    public IReadOnlyList<IepChange> RemoveBehaviour(IepBehaviour behaviour, IepValue responsible, DateTimeOffset now)
    {
        behaviours.Remove(behaviour);
        return ChangedIn(IepSection.BehaviourPlan, ServiceValue.Removed(behaviour.Values(responsible, LinkedTo(behaviour)), behaviour.Name), now);
    }

    /// <summary>The objective that measures the behaviour.</summary>
    public IepObjective? LinkedTo(IepBehaviour behaviour) => objectives.SingleOrDefault(o => o.Id == behaviour.ObjectiveId);

    public bool MeasuresBehaviour(IepObjective objective) => behaviours.Any(b => b.ObjectiveId == objective.Id);

    // ---- transition plan

    /// <summary>Starts the one transition plan, or changes it.</summary>
    public IReadOnlyList<IepChange> ChangeTransition(TransitionType type, DateOnly expectedOn, DateTimeOffset now)
    {
        ServiceValue[] before = IepTransition.ValuesOf(Transition);
        Transition ??= IepTransition.Of(Id);
        Transition.Take(type, expectedOn);
        return ChangedIn(IepSection.TransitionPlan, ServiceValue.Changed(before, IepTransition.ValuesOf(Transition), of: null), now);
    }

    /// <summary>With its actions.</summary>
    /// <param name="names">Who is responsible for each action.</param>
    public IReadOnlyList<IepChange> RemoveTransition(IReadOnlyDictionary<Guid, IepValue> names, DateTimeOffset now)
    {
        IReadOnlyList<IepChange> changes =
        [
            .. ServiceValue.Changed(IepTransition.ValuesOf(Transition), IepTransition.ValuesOf(null), of: null),
            .. Transition!.Actions.SelectMany(a => ServiceValue.Removed(a.Values(names[a.ResponsibleId]), a.Name)),
        ];
        Transition = null;
        return ChangedIn(IepSection.TransitionPlan, changes, now);
    }

    public IReadOnlyList<IepChange> AddTransitionAction(TransitionActionTerms terms, IepValue responsible, DateTimeOffset now)
    {
        var action = IepTransitionAction.Of(Id, terms);
        Transition!.Add(action);
        return ChangedIn(IepSection.TransitionPlan, ServiceValue.Added(action.Values(responsible), action.Name), now);
    }

    public IReadOnlyList<IepChange> ChangeTransitionAction(
        IepTransitionAction action, TransitionActionTerms terms, IepValue before, IepValue after, DateTimeOffset now)
    {
        (ServiceValue[] old, IepValue name) = (action.Values(before), action.Name);
        action.Take(terms);
        return ChangedIn(IepSection.TransitionPlan, ServiceValue.Changed(old, action.Values(after), name), now);
    }

    public IReadOnlyList<IepChange> TickTransitionAction(IepTransitionAction action, bool isDone, Guid by, DateTimeOffset now) =>
        ChangedIn(IepSection.TransitionPlan, action.Tick(isDone, by, now), now);

    public IReadOnlyList<IepChange> RemoveTransitionAction(IepTransitionAction action, IepValue responsible, DateTimeOffset now)
    {
        Transition!.Remove(action);
        return ChangedIn(IepSection.TransitionPlan, ServiceValue.Removed(action.Values(responsible), action.Name), now);
    }

    // ---- family role

    /// <summary>
    /// Follows whether the section is on the IEP. While it is, the family activity that the catalog suggests for an objective is filled in,
    /// once for each: what somebody rewrote or took out since does not come back. When it is not, what was filled in goes, and comes again
    /// with the section.
    /// </summary>
    public IReadOnlyList<IepChange> SettleFamilyRole(DateTimeOffset now)
    {
        List<IepChange> changes = [];
        if (IsShown(IepSection.FamilyRole))
        {
            foreach (IepObjective objective in objectives.Where(o => !o.IsReadOnly))
            {
                if (objective.TakeFamilyActivity() is { } activity && familyPractices.All(p => p.ObjectiveId != objective.Id))
                {
                    familyPractices.Add(IepFamilyPractice.Of(objective, activity, isPrefilled: true, now));
                    changes.Add(objective.ChangeOf("instruction", null, IepValue.Of(activity)));
                }
            }
        }
        else
        {
            // Nobody wrote in it, so all of them are filled in.
            foreach (IepFamilyPractice practice in familyPractices)
            {
                IepObjective objective = PracticedIn(practice);
                objective.ReturnFamilyActivity();
                changes.Add(objective.ChangeOf("instruction", IepValue.Of(practice.Instruction), null));
            }

            familyPractices.Clear();
        }

        return ChangedIn(IepSection.FamilyRole, changes, now);
    }

    public IReadOnlyList<IepChange> ChangeFamilyContact(FamilyContact next, DateTimeOffset now)
    {
        IReadOnlyList<IepChange> changes = ServiceValue.Changed(FamilyContact.Values, next.Values, of: null);
        (FamilyContactHow, FamilyContactHowOften, FamilyGuidance) = (next.ContactHow, next.ContactHowOften, next.Guidance);
        return changes.Count == 0 ? [] : ChangedIn(IepSection.FamilyRole, [.. changes, .. SettleFamilyRole(now)], now);
    }

    public IReadOnlyList<IepChange> AddFamilyPractice(IepObjective objective, BilingualText instruction, DateTimeOffset now)
    {
        familyPractices.Add(IepFamilyPractice.Of(objective, instruction, isPrefilled: false, now));
        return ChangedIn(IepSection.FamilyRole, [objective.ChangeOf("instruction", null, IepValue.Of(instruction)), .. SettleFamilyRole(now)], now);
    }

    public IReadOnlyList<IepChange> ChangeFamilyPractice(IepFamilyPractice practice, BilingualText instruction, DateTimeOffset now)
    {
        var before = IepValue.Of(practice.Instruction);
        return practice.Rewrite(instruction)
            ? ChangedIn(IepSection.FamilyRole, [PracticedIn(practice).ChangeOf("instruction", before, IepValue.Of(instruction))], now)
            : [];
    }

    public IReadOnlyList<IepChange> RemoveFamilyPractice(IepFamilyPractice practice, DateTimeOffset now)
    {
        familyPractices.Remove(practice);
        return ChangedIn(
            IepSection.FamilyRole,
            [PracticedIn(practice).ChangeOf("instruction", IepValue.Of(practice.Instruction), null), .. SettleFamilyRole(now)], now);
    }

    public IepObjective PracticedIn(IepFamilyPractice practice) => objectives.Single(o => o.Id == practice.ObjectiveId);

    /// <summary>What the family can be asked to do now: what the family role has, and the family activity suggested for an objective when the family
    /// role does not have it in these words. Only for objectives that are still worked on.</summary>
    public IEnumerable<ActivityAtHome> ToDoAtHome()
    {
        foreach (IepObjective objective in objectives.Where(o => !o.IsReadOnly && !o.IsPending).OrderBy(o => o.Priority ?? int.MaxValue).ThenBy(o => o.Id))
        {
            IepFamilyPractice? practice = familyPractices.SingleOrDefault(p => p.ObjectiveId == objective.Id);
            if (practice is not null)
            {
                yield return new ActivityAtHome(practice.Id, IsSuggested: false, objective, practice.Instruction);
            }

            BilingualText suggested = new(objective.FamilyActivityAr, objective.FamilyActivityEn);
            if (suggested is not { Ar: null, En: null } && suggested != practice?.Instruction)
            {
                yield return new ActivityAtHome(objective.Id, IsSuggested: true, objective, suggested);
            }
        }
    }

    // ---- consultation

    public IReadOnlyList<IepChange> AddConsultation(ConsultationTerms terms, Guid by, DateTimeOffset now)
    {
        var entry = IepConsultation.Of(Id, terms, by, now);
        consultations.Add(entry);
        return ChangedIn(IepSection.Consultation, ServiceValue.Added(entry.Values, entry.Name), now);
    }

    public IReadOnlyList<IepChange> CorrectConsultation(IepConsultation entry, ConsultationTerms terms, Guid by, DateTimeOffset now) =>
        ChangedIn(IepSection.Consultation, entry.Correct(terms, by, now), now);

    public IReadOnlyList<IepChange> RemoveConsultation(IepConsultation entry, DateTimeOffset now)
    {
        consultations.Remove(entry);
        return ChangedIn(IepSection.Consultation, ServiceValue.Removed(entry.Values, entry.Name), now);
    }

    // ---- what the rest of the IEP does to the sections

    /// <summary>An objective that leaves the IEP takes what the family practises for it along, and the links to it. Called while the IEP still
    /// has it.</summary>
    private List<IepChange> LeaveSections(IepObjective objective, DateTimeOffset now)
    {
        List<IepChange> changes = [];
        foreach (IepFamilyPractice practice in familyPractices.Where(p => p.ObjectiveId == objective.Id).ToArray())
        {
            changes.AddRange(RemoveFamilyPractice(practice, now));
        }

        foreach (IepBehaviour behaviour in behaviours.Where(b => b.ObjectiveId == objective.Id))
        {
            behaviour.Unlink();
            changes.AddRange(ChangedIn(
                IepSection.BehaviourPlan, [new IepChange("linkedObjective", IepValue.Of(objective.Performance), null, behaviour.Name)], now));
        }

        return changes;
    }

    /// <summary>Takes the settings, and does what follows from it for the sections.</summary>
    /// <returns>What came to the family role by itself, or went.</returns>
    private IReadOnlyList<IepChange> TakeWithSections(IepSettings next, DateTimeOffset now)
    {
        IepSection[] all = Enum.GetValues<IepSection>();
        IepSection[] before = [.. all.Where(IsShown)];
        Take(next);
        changedSections.UnionWith(all.Where(s => before.Contains(s) != IsShown(s)));
        return SettleFamilyRole(now);
    }

    private IReadOnlyList<IepChange> ChangedIn(IepSection section, IReadOnlyList<IepChange> changes, DateTimeOffset now)
    {
        if (changes.Count > 0)
        {
            changedSections.Add(section);
        }

        return Changed(changes, now);
    }
}
