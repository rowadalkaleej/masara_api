namespace Iep.Domain.Ieps;

/// <summary>What activating an IEP needs and sets.</summary>
internal sealed partial class IndividualPlan
{
    /// <summary>The state of a section, as the catalog calls it, that has to be filled before the activation.</summary>
    public const string Required = "Required";

    // What can be missing, beside the sections. The names are sent.
    public const string StudentLeft = "StudentLeft";
    public const string NeedsPlacement = "Placement";
    public const string NeedsObjective = "ApprovedObjective";
    public const string NeedsSessionService = "SessionService";

    /// <summary>The day it was activated, in the branch of the student. It never changes. Null on a Draft, like the end date.</summary>
    public DateOnly? StartDate { get; private set; }

    /// <summary>Its last day.</summary>
    public DateOnly? EndDate { get; private set; }

    /// <summary>The parts that a Supervisor confirmed for the guardians, by their names in the catalog. Null until the activation: the
    /// guardians see nothing before. <see cref="GuardianSees"/> only says what is selected before somebody confirms.</summary>
    public IReadOnlyList<string>? GuardianView { get; private set; }

    /// <summary>Who confirmed it the last time.</summary>
    public Guid? GuardianViewBy { get; private set; }
    public DateTimeOffset? GuardianViewAt { get; private set; }

    /// <summary>A Supervisor chose to show it to the guardians although it is Cancelled. False in every other status.</summary>
    public bool IsCancelledShown { get; private set; }

    /// <summary>The parts that the guardians see now. A Cancelled IEP is hidden from them until a Supervisor shows it.</summary>
    public IReadOnlyList<string> PartsSeenByGuardians => Status == IepStatus.Cancelled && !IsCancelledShown ? [] : GuardianView ?? [];

    /// <summary>Whether the guardians see any part of it.</summary>
    public bool IsVisibleToGuardians => PartsSeenByGuardians.Count > 0;

    /// <summary>The last day that its length gives.</summary>
    /// <param name="yearEnd">Of the current academic year; null when there is none.</param>
    /// <returns>Null when the length is that of the academic year, and there is none or it is over.</returns>
    public DateOnly? EndFrom(DateOnly start, DateOnly? yearEnd) =>
        LengthMonths is { } months ? start.AddMonths(months).AddDays(-1) : yearEnd >= start ? yearEnd : null;

    /// <summary>Everything that stands in the way of activating it, by name. A consultation is logged on an Active IEP only, so a required
    /// one is not in it.</summary>
    /// <param name="services">Its session services.</param>
    /// <param name="careTeam">The care team members with access.</param>
    /// <param name="hasStudentLeft">The student is neither an applicant nor enrolled. It is named first: no edit of the IEP settles it.</param>
    /// <param name="today">In the branch of the student.</param>
    public IReadOnlyList<string> MissingToActivate(
        IEnumerable<SessionService> services, IReadOnlySet<Guid> careTeam, bool hasStudentLeft, DateOnly today)
    {
        List<string> missing = [];
        if (hasStudentLeft)
        {
            missing.Add(StudentLeft);
        }

        if (Placement is null)
        {
            missing.Add(NeedsPlacement);
        }

        if (!objectives.Any(o => !o.IsPending && !o.IsReadOnly && o.ResponsibleId is { } responsible && careTeam.Contains(responsible)))
        {
            missing.Add(NeedsObjective);
        }

        if (!services.Any(s => !s.HasEnded(today) && careTeam.Contains(s.ProviderId)))
        {
            missing.Add(NeedsSessionService);
        }

        missing.AddRange(Enum.GetValues<IepSection>().Where(s => s != IepSection.Consultation && IsUnfilled(s)).Select(s => s.ToString()));
        return missing;
    }

    /// <summary>The settings require the section, and it has no entry.</summary>
    public bool IsUnfilled(IepSection section) => StateOf(section) == Required && !HasEntry(section);

    /// <param name="guardianView">What the Supervisor confirmed, in the order of the catalog.</param>
    public IReadOnlyList<IepChange> Activate(DateOnly start, DateOnly end, IReadOnlyList<string> guardianView, Guid by, DateTimeOffset now)
    {
        IepChange status = new("status", IepValue.Of(Status.ToString()), IepValue.Of(nameof(IepStatus.Active)));
        (Status, StartDate, EndDate) = (IepStatus.Active, start, end);
        return Changed(
            [
                status, new IepChange("startDate", null, IepValue.Of(StartDate)), new IepChange("endDate", null, IepValue.Of(EndDate)),
                .. ChangeGuardianView(guardianView, by, now),
            ], now);
    }

    /// <param name="next">In the order of the catalog.</param>
    public IReadOnlyList<IepChange> ChangeGuardianView(IReadOnlyList<string> next, Guid by, DateTimeOffset now)
    {
        if (GuardianView is { } confirmed && confirmed.SequenceEqual(next))
        {
            return [];
        }

        IepChange change = new("guardianView", ShownAs(GuardianView), ShownAs(next));
        (GuardianView, GuardianViewBy, GuardianViewAt) = ([.. next], by, now);
        return Changed([change], now);

        static IepValue? ShownAs(IReadOnlyList<string>? parts) => parts is null ? null : IepValue.Of(string.Join(',', parts));
    }

    /// <summary>Shows a Cancelled IEP to the guardians, or hides it again.</summary>
    public IReadOnlyList<IepChange> ShowCancelled(bool isShown, DateTimeOffset now)
    {
        if (isShown == IsCancelledShown)
        {
            return [];
        }

        IepChange change = new("cancelledShown", ShownAs(IsCancelledShown), ShownAs(isShown));
        IsCancelledShown = isShown;
        return Changed([change], now);

        static IepValue? ShownAs(bool value) => IepValue.Of(value ? "true" : "false");
    }
}
