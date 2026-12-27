using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <param name="EarlierTimetables">Null for who may not open them.</param>
internal sealed record IepSupportParts(
    IepAccommodations Accommodations, IReadOnlyList<IepSessionFormItem> SessionForms, IepFileItem? Timetable,
    IReadOnlyList<IepFileItem>? EarlierTimetables, IepTeamMeetingItem? TeamMeeting);

/// <summary>The accommodations, the session forms, the class timetable and the team meeting of an IEP as the API shows them.</summary>
internal sealed class IepSupportReads(IepDbContext db, IUserDirectory users)
{
    /// <param name="iep">With its session forms.</param>
    /// <param name="access">The caller's, to the student of the IEP.</param>
    public async Task<IepSupportParts> ItemAsync(IndividualPlan iep, StudentIepRights access, CancellationToken ct)
    {
        List<IepAccommodation> accommodations = await db.Accommodations.AsNoTracking().Include(a => a.Subjects).Where(a => a.IepId == iep.Id).ToListAsync(ct);
        Dictionary<Guid, IepSuggestion> suggestions = await db.Suggestions.AsNoTracking()
            .Where(s => s.IepId == iep.Id && s.Kind == SuggestionKind.Accommodation).ToDictionaryAsync(s => s.Id, ct);
        bool supervises = access.Right == IepRight.Change;
        List<ClassTimetable> timetables = await db.ClassTimetables.AsNoTracking()
            .Where(t => t.IepId == iep.Id && (supervises || t.ReplacedAt == null)).ToListAsync(ct);
        IepTeamMeeting? meeting = await db.TeamMeetings.AsNoTracking().SingleOrDefaultAsync(m => m.IepId == iep.Id, ct);
        List<MeetingCopy> copies = await db.MeetingCopies.AsNoTracking().Where(c => c.IepId == iep.Id && (supervises || c.ReplacedAt == null)).ToListAsync(ct);
        IEnumerable<Guid?> named =
        [
            .. suggestions.Values.Select(s => (Guid?)s.SuggestedBy), .. suggestions.Values.Select(s => s.DecidedBy),
            .. iep.SessionForms.Select(f => f.AddedBy), .. timetables.Select(t => (Guid?)t.AttachedBy),
            meeting?.RecordedBy, .. copies.Select(c => (Guid?)c.AttachedBy),
        ];
        var people = (await users.GetManyAsync(named.OfType<Guid>().Distinct(), ct)).ToDictionary(u => u.Id, IepServiceReads.PersonOf);
        (IepFileItem? timetable, IReadOnlyList<IepFileItem>? earlierTimetables) = IepFileReads.ItemsOf(timetables, supervises, people);
        (IepFileItem? copy, IReadOnlyList<IepFileItem>? earlierCopies) = IepFileReads.ItemsOf(copies, supervises, people);

        return new IepSupportParts(
            new IepAccommodations(
                [.. InOrder(accommodations.Where(a => a.AddedAt is not null)).Select(AccommodationOf)],
                [
                    .. accommodations.Where(a => a.AddedAt is null).Select(AccommodationOf).OrderBy(a => a.Suggestion!.DecidedAt is not null)
                        .ThenByDescending(a => a.Suggestion!.SuggestedAt),
                ],
                iep.IsOpen && access.MaySuggest),
            [
                .. iep.SessionForms.OrderBy(f => f.SessionFormCode, StringComparer.Ordinal).Select(f => new IepSessionFormItem(
                    f.Id, IepReads.Entry(f.Entry), f.AddedBy is { } by ? people[by] : null, f.AddedAt)),
            ],
            timetable, earlierTimetables,
            meeting is null ? null : new IepTeamMeetingItem(
                meeting.HeldOn, meeting.Attendees, people[meeting.RecordedBy], meeting.RecordedAt, copy, earlierCopies));

        IepAccommodationItem AccommodationOf(IepAccommodation a) => new(
            a.Id, IepReads.Entry(a.Entry), a.Type.ToString(), a.Subjects.Count == 0, SubjectsOf(a), a.Note,
            a.SuggestionId is { } id ? SuggestionOf(suggestions[id], people) : null);
    }

    /// <summary>By the six types, then by code.</summary>
    public static IEnumerable<IepAccommodation> InOrder(IEnumerable<IepAccommodation> accommodations) =>
        accommodations.OrderBy(a => a.Type).ThenBy(a => a.AccommodationCode, StringComparer.Ordinal);

    public static IReadOnlyList<IepEntry> SubjectsOf(IepAccommodation a) =>
        [.. a.Subjects.OrderBy(s => s.SubjectCode, StringComparer.Ordinal).Select(s => IepReads.Entry(s.Subject))];

    public static IepPlacementItem? PlacementOf(IndividualPlan iep) =>
        iep.Placement is { } p ? new IepPlacementItem(p.Kind.ToString(), p.PeriodsPerWeek, p.SharedActivities) : null;

    public static IepSuggestionItem SuggestionOf(IepSuggestion s, IReadOnlyDictionary<Guid, IepPerson> people) => new(
        s.Id, s.Status.ToString(), people[s.SuggestedBy], s.SuggestedAt, s.DecidedBy is { } by ? people[by] : null, s.DecidedAt, s.Reason,
        s.RejectCode?.ToString());
}
