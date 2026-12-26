using Diagnosis.Domain.MedicalDiagnoses;
using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>Stored by name.</summary>
internal enum SectionState
{
    Open,

    /// <summary>Open again: a Supervisor sent it back with a reason.</summary>
    Returned,
    Signed,
}

/// <summary>What the ratings <see cref="From"/> to <see cref="To"/> meant when a section was signed.</summary>
internal sealed record SignedRatingMeaning(int From, int To, string NameAr, string NameEn);

/// <summary>What is written in a section, besides its items and tools.</summary>
internal sealed record SectionTexts(string? Observations, string? Strengths, string? Needs, string? Note, bool IsNoteInternal);

/// <summary>
/// The part of an educational diagnosis that one discipline fills and signs (glossary: Diagnosis section). The names stay as
/// the catalog had them when it was picked. Nothing in a signed one changes until it is returned. The audit log says who changed what and
/// when, without the texts.
/// </summary>
internal sealed class DiagnosisSection : IAuditable
{
    public const int TextMaxLength = 8000;
    public const int NoteMaxLength = 2000;
    public const int ReasonMaxLength = 1000;

    private readonly List<SectionSkillItem> items = [];
    private readonly List<ToolResult> tools = [];
    private readonly List<SectionChecklist> checklists = [];

    private DiagnosisSection()
    {
    }

    public Guid Id { get; private set; }
    public Guid EducationalDiagnosisId { get; private set; }
    public Guid DisciplineId { get; private set; }
    public string DisciplineCode { get; private set; } = string.Empty;
    public string DisciplineNameAr { get; private set; } = string.Empty;
    public string DisciplineNameEn { get; private set; } = string.Empty;
    public SectionState State { get; private set; }
    public Guid PickedBy { get; private set; }
    public DateTimeOffset PickedAt { get; private set; }

    /// <summary>Null: the Supervisors fill it. Someone who leaves the care team stays named here until it is given to
    /// somebody else.</summary>
    public Guid? AssigneeId { get; private set; }
    public DateTimeOffset? AssignedAt { get; private set; }

    [AuditIgnore]
    public string? Observations { get; private set; }

    [AuditIgnore]
    public string? Strengths { get; private set; }

    [AuditIgnore]
    public string? Needs { get; private set; }

    [AuditIgnore]
    public string? Note { get; private set; }

    /// <summary>The note is for the school only.</summary>
    public bool IsNoteInternal { get; private set; }

    /// <summary>Why it was last returned, kept after it is signed again.</summary>
    [AuditIgnore]
    public string? ReturnReason { get; private set; }
    public Guid? ReturnedBy { get; private set; }
    public DateTimeOffset? ReturnedAt { get; private set; }

    /// <summary>Who signed it under their own account; null while it is not signed.</summary>
    public Guid? SignedBy { get; private set; }
    public DateTimeOffset? SignedAt { get; private set; }

    /// <summary>The wording of the rating scale it was signed with. Null while it is not signed, and on one that was signed before
    /// this was kept: then the catalog says what the ratings mean.</summary>
    public IReadOnlyList<SignedRatingMeaning>? RatingMeanings { get; private set; }
    public uint Version { get; private set; }

    /// <summary>The removed ones too, when they are loaded.</summary>
    public IReadOnlyList<SectionSkillItem> Items => items;

    /// <summary>The removed ones too, when they are loaded.</summary>
    public IReadOnlyList<ToolResult> Tools => tools;

    public IReadOnlyList<SectionChecklist> Checklists => checklists;

    public IEnumerable<SectionSkillItem> CurrentItems => items.Where(i => i.RemovedAt is null).OrderBy(i => i.Position);

    public IEnumerable<ToolResult> CurrentTools => tools.Where(t => t.RemovedAt is null).OrderBy(t => t.Position);

    public static DiagnosisSection Pick(Guid educationalDiagnosisId, PickedEntry discipline, IEnumerable<PickedSkillItem> skillItems, Guid by, DateTimeOffset now)
    {
        DiagnosisSection section = new()
        {
            Id = Guid.CreateVersion7(),
            EducationalDiagnosisId = educationalDiagnosisId,
            DisciplineId = discipline.Id,
            DisciplineCode = discipline.Code,
            DisciplineNameAr = discipline.NameAr,
            DisciplineNameEn = discipline.NameEn,
            State = SectionState.Open,
            PickedBy = by,
            PickedAt = now,
        };
        section.Put(skillItems, by, now);
        return section;
    }

    /// <summary>The same section for a later diagnosis, with its items and checklists and nothing filled in. A checklist among
    /// <paramref name="newVersions"/> comes with the items of that version, and without those that only its old one has.
    /// An item that was also on the section by itself, or on a checklist that keeps its version, stays. It asks what it did,
    /// unless only new versions have it now: then what they ask.</summary>
    public DiagnosisSection CopyTo(
        Guid educationalDiagnosisId, IReadOnlyDictionary<Guid, PickedChecklist> newVersions, Guid by, DateTimeOffset now)
    {
        DiagnosisSection copy = Pick(educationalDiagnosisId, new PickedEntry(DisciplineId, DisciplineCode, DisciplineNameAr, DisciplineNameEn), [], by, now);
        var asksNow = checklists.Where(c => !IsKept(c.ChecklistId)).SelectMany(c => newVersions[c.ChecklistId].Items).Select(i => i.Item)
            .DistinctBy(i => i.Id).ToDictionary(i => i.Id);
        foreach (SectionSkillItem item in CurrentItems)
        {
            bool isOnKept = item.Places.Any(p => IsKept(p.ChecklistId));
            if (isOnKept || item.IsByItself)
            {
                copy.items.Add(item.CopyTo(copy.Id, isOnKept ? null : asksNow.GetValueOrDefault(item.SkillItemId), IsKept, by, now));
            }
        }

        // A moment apart, because checklists are shown in the order they were added.
        foreach (SectionChecklist checklist in checklists.OrderBy(c => c.AddedAt).ThenBy(c => c.Id))
        {
            now = now.AddMicroseconds(1);
            if (newVersions.TryGetValue(checklist.ChecklistId, out PickedChecklist? newVersion))
            {
                copy.Put(newVersion, by, now);
            }
            else
            {
                copy.checklists.Add(checklist.CopyTo(copy.Id, by, now));
            }
        }

        return copy;

        bool IsKept(Guid checklistId) => !newVersions.ContainsKey(checklistId);
    }

    /// <summary>To a member of the care team, or null to keep it for the Supervisors.</summary>
    public Result GiveTo(Guid? assignee, DateTimeOffset now)
    {
        if (State == SectionState.Signed)
        {
            return DiagnosisErrors.SectionSigned;
        }

        AssigneeId = assignee;
        AssignedAt = assignee is null ? null : now;
        return Result.Success();
    }

    public Result Write(SectionTexts texts)
    {
        if (State == SectionState.Signed)
        {
            return DiagnosisErrors.SectionSigned;
        }

        Observations = OptionalText.Clean(texts.Observations);
        Strengths = OptionalText.Clean(texts.Strengths);
        Needs = OptionalText.Clean(texts.Needs);
        Note = OptionalText.Clean(texts.Note);
        IsNoteInternal = texts.IsNoteInternal;
        return Result.Success();
    }

    /// <summary>Makes these the tool results, in this order. A result is known by its tool and date: one that is still there
    /// stays, one that is gone is kept as removed.</summary>
    public Result Record(IReadOnlyList<RecordedTool> results, Guid by, DateTimeOffset now)
    {
        if (State == SectionState.Signed)
        {
            return DiagnosisErrors.SectionSigned;
        }

        List<ToolResult> left = [.. CurrentTools];
        for (int position = 0; position < results.Count; position++)
        {
            RecordedTool sent = results[position];
            if (left.Find(t => t.ToolId == sent.Tool.Id && t.AppliedOn == sent.AppliedOn) is { } known)
            {
                left.Remove(known);
                known.Change(position, sent.Scores);
            }
            else
            {
                tools.Add(ToolResult.Record(Id, position, sent, by, now));
            }
        }

        left.ForEach(t => t.Remove(by, now));
        return Result.Success();
    }

    /// <summary>The items of its checklists that were taken off it, each as it was last. They can come back whatever the
    /// catalog offers now. Needs the removed items loaded.</summary>
    public IReadOnlyList<SectionSkillItem> OffChecklists()
    {
        var there = CurrentItems.Select(i => i.SkillItemId).ToHashSet();
        return
        [
            .. items.Where(i => i.RemovedAt is not null && i.Places.Count > 0 && !there.Contains(i.SkillItemId))
                .GroupBy(i => i.SkillItemId).Select(g => g.MaxBy(i => i.RemovedAt)!).OrderBy(i => i.Position),
        ];
    }

    /// <summary>Puts the items after the ones that are there. An item that was removed before comes as a new one, without its
    /// old answer, and one of a checklist goes back to its place there. Needs the removed items loaded.</summary>
    public Result Put(IEnumerable<PickedSkillItem> skillItems, Guid by, DateTimeOffset now)
    {
        if (State == SectionState.Signed)
        {
            return DiagnosisErrors.SectionSigned;
        }

        var removed = OffChecklists().ToDictionary(i => i.SkillItemId);
        int position = NextPosition;
        foreach (PickedSkillItem picked in skillItems)
        {
            Add(picked, position++, isByItself: true, removed, by, now);
        }

        return Result.Success();
    }

    /// <summary>Puts the items of the checklist after the ones that are there, in its order. One that is there already stays
    /// the same item with its answer, and moves to its place on the checklist. It keeps its place on the checklists before,
    /// and one that was removed gets it back. Needs the removed items loaded.</summary>
    public Result Put(PickedChecklist checklist, Guid by, DateTimeOffset now)
    {
        if (State == SectionState.Signed)
        {
            return DiagnosisErrors.SectionSigned;
        }

        checklists.Add(SectionChecklist.Put(Id, checklist, by, now));
        var there = CurrentItems.ToDictionary(i => i.SkillItemId);
        var removed = OffChecklists().ToDictionary(i => i.SkillItemId);
        int position = NextPosition;
        foreach (PickedChecklistItem picked in checklist.Items)
        {
            SectionSkillItem item = there.TryGetValue(picked.Item.Id, out SectionSkillItem? known)
                ? known : Add(picked.Item, position, isByItself: false, removed, by, now);
            item.PlaceOn(checklist.Id, picked.SectionAr, picked.SectionEn, position++);
        }

        return Result.Success();
    }

    /// <summary>What the answers it has now come to.</summary>
    public SectionResults Results(int weakPointLine, int studentAgeInMonths) =>
        SectionResults.Calculate([.. CurrentItems.Select(i => i.ToSkillItem())], weakPointLine, studentAgeInMonths);

    /// <summary>Whether it can be signed with these proposals, at most one for each item: every weak point has one with a
    /// priority, and a strength can have one for the IEP. The weak points are those of the answers it has now.</summary>
    public Result CheckProposals(IReadOnlyList<DecidedItem> proposed, int weakPointLine, int studentAgeInMonths)
    {
        SectionResults results = Results(weakPointLine, studentAgeInMonths);
        HashSet<Guid> undecided = [.. results.WeakPoints];
        var items = CurrentItems.ToDictionary(i => i.Id, i => i.SkillItemId);
        foreach (DecidedItem proposal in proposed)
        {
            if (!items.TryGetValue(proposal.ItemId, out Guid skillItemId))
            {
                return DiagnosisErrors.ItemNotOnSection;
            }

            if (undecided.Remove(skillItemId))
            {
                if (proposal.Priority is null)
                {
                    return DiagnosisErrors.PriorityRequired;
                }
            }
            else if (proposal.Decision != DecisionKind.AddToIep || !results.Strengths.Contains(skillItemId))
            {
                return DiagnosisErrors.ProposalNotAllowed;
            }
        }

        return undecided.Count > 0 ? DiagnosisErrors.WeakPointsUndecided : Result.Success();
    }

    /// <summary>Makes the proposals of the signature before this one history.</summary>
    public Result ReplaceProposals(DateTimeOffset now)
    {
        if (State == SectionState.Signed)
        {
            return DiagnosisErrors.SectionSigned;
        }

        foreach (SectionSkillItem item in CurrentItems)
        {
            item.Proposal?.Replace(now);
        }

        return Result.Success();
    }

    /// <param name="proposed">Checked with <see cref="CheckProposals"/>.</param>
    /// <param name="ratingMeanings">Those of the catalog now.</param>
    public Result Sign(IReadOnlyList<DecidedItem> proposed, IReadOnlyList<SignedRatingMeaning> ratingMeanings, Guid by, DateTimeOffset now)
    {
        if (State == SectionState.Signed)
        {
            return DiagnosisErrors.SectionSigned;
        }

        foreach (DecidedItem proposal in proposed)
        {
            items.Single(i => i.Id == proposal.ItemId).Propose(proposal, by, now);
        }

        State = SectionState.Signed;
        SignedBy = by;
        SignedAt = now;
        RatingMeanings = ratingMeanings;
        return Result.Success();
    }

    public Result Return(string reason, Guid by, DateTimeOffset now)
    {
        if (State != SectionState.Signed)
        {
            return DiagnosisErrors.SectionNotSigned;
        }

        State = SectionState.Returned;
        SignedBy = null;
        SignedAt = null;
        RatingMeanings = null;
        ReturnReason = reason.Trim();
        ReturnedBy = by;
        ReturnedAt = now;
        return Result.Success();
    }

    private SectionSkillItem Add(
        PickedSkillItem picked, int position, bool isByItself, Dictionary<Guid, SectionSkillItem> removed, Guid by, DateTimeOffset now)
    {
        var item = SectionSkillItem.Put(Id, position, picked, isByItself, by, now);
        items.Add(item);
        if (removed.TryGetValue(picked.Id, out SectionSkillItem? before))
        {
            item.PlaceAs(before);
        }

        return item;
    }

    /// <summary>After the removed ones too: an item of a checklist can come back to its place.</summary>
    private int NextPosition => items.Count == 0 ? 0 : items.Max(i => i.Position) + 1;
}
