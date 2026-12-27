using BuildingBlocks.Definitions;
using Diagnosis.Contracts.EducationalDiagnoses;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>What a new Draft takes from the IEP before it, however the Draft came about: the placement, the services with the medical texts, and the
/// accommodations. The care team is that of the student, so there is nothing to copy. An entry that the catalog no longer has as active and a service
/// that has ended stay behind. A person without access comes along by name, as after a move to another branch.</summary>
internal sealed class CarryOverWrites(IepDbContext db, IDefinitionDirectory definitions, BranchDateReads dates)
{
    /// <summary>The fields of the first line of the history that name what stayed behind. With a capital they are the kinds of
    /// <see cref="IepToSettle"/>.</summary>
    public const string LeftOut = "leftOut";
    private const string LeftOutSessionService = $"{LeftOut}SessionService";
    private const string LeftOutSupportService = $"{LeftOut}SupportService";
    private const string LeftOutAccommodation = $"{LeftOut}Accommodation";
    private const string LeftOutSessionForm = $"{LeftOut}SessionForm";

    /// <summary>The IEP that a Draft from a diagnosis takes from: the Active one, else the one that was Completed last. A Cancelled one is none:
    /// it was stopped early or made by mistake.</summary>
    public Task<IndividualPlan?> EarlierAsync(Guid studentId, CancellationToken ct) =>
        db.Ieps.AsNoTracking().Where(i => i.StudentId == studentId && (i.Status == IepStatus.Active || i.Status == IepStatus.Completed))
            .OrderBy(i => i.EndedAt != null).ThenByDescending(i => i.EndedAt).FirstOrDefaultAsync(ct);

    /// <summary>Those of the entries that are no longer active. None of them can have been deleted, because an IEP uses it.</summary>
    public async Task<IReadOnlySet<Guid>> RetiredAsync(IEnumerable<Guid> entries, CancellationToken ct) =>
        (await definitions.GetManyAsync(entries.Distinct(), ct)).Where(d => !d.IsActive).Select(d => d.Id).ToHashSet();

    /// <summary>What the history says of the session forms that stay behind.</summary>
    public static IEnumerable<IepChange> LeftOutForms(IndividualPlan earlier, IReadOnlySet<Guid> retired) =>
        earlier.SessionForms.Where(f => retired.Contains(f.SessionFormId)).Select(f => LeftOutOf(LeftOutSessionForm, f.Entry));

    /// <summary>Puts new rows on the context. The caller saves them with the Draft.</summary>
    /// <returns>Where it came from and what stayed behind, for the first line of the history.</returns>
    public async Task<IReadOnlyList<IepChange>> CarryAsync(
        IndividualPlan earlier, IndividualPlan next, StudentSummary student, Guid by, DateTimeOffset now, CancellationToken ct)
    {
        DateOnly today = await dates.TodayAsync(student, ct);
        SessionService[] sessions =
        [
            .. (await db.SessionServices.AsNoTracking().Where(s => s.IepId == earlier.Id).ToListAsync(ct))
                .Where(s => !s.HasEnded(today)).OrderBy(s => s.AddedAt).ThenBy(s => s.Id),
        ];
        SupportService[] support =
        [
            .. (await db.SupportServices.AsNoTracking().Where(s => s.IepId == earlier.Id && s.AddedAt != null).ToListAsync(ct))
                .Where(s => !s.HasEnded(today)).OrderBy(s => s.AddedAt).ThenBy(s => s.Id),
        ];
        List<IepAccommodation> accommodations = await db.Accommodations.AsNoTracking().Include(a => a.Subjects)
            .Where(a => a.IepId == earlier.Id && a.AddedAt != null).OrderBy(a => a.AddedAt).ThenBy(a => a.Id).ToListAsync(ct);
        IReadOnlySet<Guid> retired = await RetiredAsync(
            [.. sessions.Select(s => s.ServiceId), .. support.Select(s => s.ServiceId), .. accommodations.Select(a => a.AccommodationId)], ct);

        next.ComeAfter(earlier);
        db.SessionServices.AddRange(sessions.Where(s => !retired.Contains(s.ServiceId)).Select(s => s.CarryTo(next.Id, by, now)));
        db.SupportServices.AddRange(support.Where(s => !retired.Contains(s.ServiceId)).Select(s => s.CarryTo(next.Id, by, now)));
        db.Accommodations.AddRange(accommodations.Where(a => !retired.Contains(a.AccommodationId)).Select(a => a.CarryTo(next.Id, by, now)));
        if (await db.MedicalSupport.AsNoTracking().SingleOrDefaultAsync(m => m.IepId == earlier.Id, ct) is { } medical)
        {
            db.MedicalSupport.Add(medical.CarryTo(next.Id));
        }

        return
        [
            new IepChange("preparedFrom", null, IepValue.Of(earlier.StartDate)),
            .. sessions.Where(s => retired.Contains(s.ServiceId)).Select(s => LeftOutOf(LeftOutSessionService, s.Entry)).Distinct(),
            .. support.Where(s => retired.Contains(s.ServiceId)).Select(s => LeftOutOf(LeftOutSupportService, s.Entry)).Distinct(),
            .. accommodations.Where(a => retired.Contains(a.AccommodationId)).Select(a => LeftOutOf(LeftOutAccommodation, a.Entry)),
        ];
    }

    private static IepChange LeftOutOf(string field, PickedEntry entry) => new(field, IepValue.Of(entry), null);
}

/// <summary>What a Supervisor has to do with what came from an earlier IEP: what needs somebody else or another
/// end date, and which objectives go on.</summary>
internal sealed class CarryOverReads(IepDbContext db, ProgressReads progress, CareTeamReads careTeams, IUserDirectory users, BranchDateReads dates)
{
    /// <summary>Null on an IEP that is no Draft or that was prepared from no other one, and for who may not change it.</summary>
    /// <param name="iep">With its parts.</param>
    /// <param name="earlier">The one it was prepared from.</param>
    public async Task<IepCarriedOver?> OfAsync(IndividualPlan iep, IndividualPlan? earlier, StudentIepRights access, CancellationToken ct) =>
        earlier is null || iep.Status != IepStatus.Draft || access.Right != IepRight.Change
            ? null
            : new IepCarriedOver(await ToSettleAsync(iep, earlier, access.Student!, ct), OffersObjectives(iep, earlier), iep.ObjectivesChosenAt);

    /// <summary>A re-diagnosis has weak points of its own, and they give the objectives.</summary>
    public static bool OffersObjectives(IndividualPlan iep, IndividualPlan earlier) => iep.EducationalDiagnosisId == earlier.EducationalDiagnosisId;

    /// <summary>The IEP whose objectives are offered for this Draft, with its parts, as it is now; null when there is none.</summary>
    public async Task<IndividualPlan?> EarlierWithObjectivesAsync(IndividualPlan iep, CancellationToken ct) =>
        iep.PreparedFromId is { } id
            && await db.Ieps.AsNoTracking().Include(i => i.Objectives).ThenInclude(o => o.Sources).WithParts().SingleAsync(i => i.Id == id, ct) is { } earlier
            && OffersObjectives(iep, earlier) ? earlier : null;

    /// <summary>What each of the objectives starts from on the next IEP, by its id: the latest result of a session that counts. Without one it keeps the
    /// baseline it had. This is the one place for it.</summary>
    public async Task<IReadOnlyDictionary<Guid, StartingBaseline>> BaselinesAsync(IReadOnlyCollection<IepObjective> objectives, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, ObjectiveProgress> now = await progress.OfAsync(objectives, ct);
        return objectives.ToDictionary(o => o.Id, o => now[o.Id].LatestCounted is { } latest
            ? new StartingBaseline(latest.Shown, latest.HeldDate, IsCorrected: false, IsFromSession: true)
            : new StartingBaseline(o.Baseline, o.BaselineOn, o.IsBaselineCorrected, o.IsBaselineFromSession));
    }

    private async Task<IReadOnlyList<IepToSettle>> ToSettleAsync(
        IndividualPlan iep, IndividualPlan earlier, StudentSummary student, CancellationToken ct)
    {
        // A service that ends by this day is over when this IEP starts, unless somebody activates it before the earlier one ends.
        DateOnly today = await dates.TodayAsync(student, ct);
        DateOnly lastBefore = earlier.Status == IepStatus.Active && earlier.EndDate > today ? earlier.EndDate.Value : today;
        IepHistoryEntry first = await db.History.AsNoTracking().SingleAsync(h => h.IepId == iep.Id && h.Kind == IepHistoryKind.Created, ct);
        List<SessionService> sessions = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id)
            .OrderBy(s => s.AddedAt).ThenBy(s => s.Id).ToListAsync(ct);
        List<SupportService> support = await db.SupportServices.AsNoTracking().Where(s => s.IepId == iep.Id && s.AddedAt != null)
            .OrderBy(s => s.AddedAt).ThenBy(s => s.Id).ToListAsync(ct);
        IepTransitionAction[] actions = [.. (iep.Transition?.Actions ?? []).Where(a => a.DoneAt is null).OrderBy(a => a.DueOn).ThenBy(a => a.Id)];
        IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(student, ct);
        IReadOnlySet<Guid> staff = await users.FilterStaffOfBranchAsync(
            student.BranchId, [.. support.Select(s => s.ResponsibleId), .. actions.Select(a => a.ResponsibleId)], ct);
        return
        [
            .. first.ReadChanges().Where(c => c.Field.StartsWith(CarryOverWrites.LeftOut, StringComparison.Ordinal))
                .Select(c => new IepToSettle($"L{c.Field[1..]}", null, new IepText(c.Before!.Ar, c.Before.En))),
            .. sessions.Where(s => !careTeam.Contains(s.ProviderId)).Select(s => new IepToSettle("SessionServiceProvider", s.Id, NameOf(s.Entry))),
            .. support.Where(s => !staff.Contains(s.ResponsibleId)).Select(s => new IepToSettle("SupportServiceResponsible", s.Id, NameOf(s.Entry))),
            .. sessions.Where(s => s.HasEnded(lastBefore)).Select(s => new IepToSettle("SessionServiceEnds", s.Id, NameOf(s.Entry))),
            .. support.Where(s => s.HasEnded(lastBefore)).Select(s => new IepToSettle("SupportServiceEnds", s.Id, NameOf(s.Entry))),
            .. iep.Behaviours.Where(b => !careTeam.Contains(b.ResponsibleId)).OrderBy(b => b.AddedAt).ThenBy(b => b.Id)
                .Select(b => new IepToSettle("BehaviourResponsible", b.Id, new IepText(b.Behaviour, b.Behaviour))),
            .. actions.Where(a => !staff.Contains(a.ResponsibleId))
                .Select(a => new IepToSettle("TransitionActionResponsible", a.Id, new IepText(a.Description, a.Description))),
            .. iep is { IsAgeRangeChosen: false, AgeRange: { } range } && (iep.AgeInMonths < range.StartMonths || iep.AgeInMonths >= range.EndMonths)
                ? [new IepToSettle("AgeRange", null, NameOf(range.Entry))] : Array.Empty<IepToSettle>(),
        ];
    }

    private static IepText NameOf(PickedEntry entry) => new(entry.NameAr, entry.NameEn);
}
