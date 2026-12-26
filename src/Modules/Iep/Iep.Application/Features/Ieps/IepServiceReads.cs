using System.Text.Json;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.EducationalDiagnoses;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>The services of an IEP as the API shows them.</summary>
internal sealed class IepServiceReads(IepDbContext db, IUserDirectory users, BranchDateReads dates, TimeProvider clock)
{
    /// <param name="iep">With its objectives.</param>
    /// <param name="access">The caller's, to the student of the IEP.</param>
    public async Task<IepServices> ItemAsync(IndividualPlan iep, StudentIepRights access, CancellationToken ct)
    {
        List<SessionService> sessions = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToListAsync(ct);
        List<SupportService> support = await db.SupportServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToListAsync(ct);
        Dictionary<Guid, IepSuggestion> suggestions = await db.Suggestions.AsNoTracking().Where(s => s.IepId == iep.Id).ToDictionaryAsync(s => s.Id, ct);
        MedicalSupport? medical = await db.MedicalSupport.AsNoTracking().SingleOrDefaultAsync(m => m.IepId == iep.Id, ct);
        DateOnly today = await TodayAsync(access.Student!, ct);
        HashSet<Guid> providers = [.. sessions.Where(s => !s.HasEnded(today)).Select(s => s.ProviderId)];
        Guid[] without = iep.IsOpen ? [.. iep.Objectives.Select(o => o.ResponsibleId).OfType<Guid>().Distinct().Where(id => !providers.Contains(id))] : [];
        Guid?[] named =
        [
            .. sessions.Select(s => (Guid?)s.ProviderId), .. support.Select(s => (Guid?)s.ResponsibleId), .. without.Select(id => (Guid?)id),
            .. suggestions.Values.Select(s => (Guid?)s.SuggestedBy), .. suggestions.Values.Select(s => s.DecidedBy),
        ];
        var people = (await users.GetManyAsync(named.OfType<Guid>(), ct)).ToDictionary(u => u.Id, PersonOf);
        return new IepServices(
            [
                .. sessions.OrderBy(s => s.HasEnded(today)).ThenBy(s => s.AddedAt).ThenBy(s => s.Id).Select(s => new IepSessionServiceItem(
                    s.Id, IepReads.Entry(s.Entry), people[s.ProviderId], s.SessionsPerWeek, s.SessionMinutes,
                    (s.IsGroup ? ServiceMode.Group : ServiceMode.Individual).ToString(), s.EntryMode.ToString(), s.StartDate, s.EndDate, s.Total,
                    s.TotalByHand is not null, s.HasEnded(today))),
            ],
            [.. support.Where(s => s.AddedAt is not null).OrderBy(s => s.HasEnded(today)).ThenBy(s => s.AddedAt).ThenBy(s => s.Id).Select(SupportOf)],
            [.. support.Where(s => s.AddedAt is null).Select(SupportOf).OrderBy(s => s.Suggestion!.DecidedAt is not null).ThenByDescending(s => s.Suggestion!.SuggestedAt)],
            [.. without.Select(id => people[id]).OrderBy(p => p.FullName, StringComparer.Ordinal).ThenBy(p => p.Id)],
            new IepMedicalSupport(medical?.StaffNote, access.ReadsMedications ? new IepMedications(medical?.Medications) : null),
            iep.IsOpen && access.MaySuggest);

        IepSupportServiceItem SupportOf(SupportService s) => new(
            s.Id, IepReads.Entry(s.Entry), s.Goal, s.Activities, s.StartDate, s.EndDate, people[s.ResponsibleId], s.OutsideCentre, s.HasEnded(today),
            s.SuggestionId is { } id ? SuggestionOf(suggestions[id]) : null);

        IepSuggestionItem SuggestionOf(IepSuggestion s) => new(
            s.Id, s.Status.ToString(), people[s.SuggestedBy], s.SuggestedAt, s.DecidedBy is { } by ? people[by] : null, s.DecidedAt, s.Reason);
    }

    /// <summary>On the clock of the branch the student is in.</summary>
    public async Task<DateOnly> TodayAsync(StudentSummary student, CancellationToken ct) =>
        BranchDateReads.DateIn(await dates.ZoneAsync(student.BranchId, ct), clock.GetUtcNow());

    public static IepPerson PersonOf(UserSummary user) => new(user.Id, user.FullName, user.FullNameEn);
}

/// <summary>Who can be given work on an IEP.</summary>
internal sealed class CareTeamReads(ICareTeamDirectory careTeams, IUserDirectory users)
{
    /// <summary>The care team members who work as a teacher or specialist in the student's branch. The others have no access.</summary>
    public async Task<IReadOnlySet<Guid>> WithAccessAsync(StudentSummary student, CancellationToken ct)
    {
        Guid[] members = [.. (await careTeams.GetMembersAsync([student.Id], ct)).Select(m => m.UserId)];
        return (await users.GetTeachersAndSpecialistsAsync([student.BranchId], members, ct)).Select(w => w.UserId).ToHashSet();
    }
}

/// <summary>A service of the catalog as it is put on an IEP.</summary>
/// <param name="SessionMinutes">The default, like <paramref name="SessionsPerWeek"/>; null when the entry has none.</param>
internal sealed record PickedService(PickedEntry Entry, ServiceMode Mode, int? SessionMinutes = null, int? SessionsPerWeek = null);

/// <summary>What the catalog's Services list offers to a student now: the standard set and what is linked to their
/// diagnoses.</summary>
internal sealed class ServiceOfferReads(ICatalogBasisDirectory basis, IOfferDirectory offer, IPickedEntryDirectory picked)
{
    public async Task<IepServiceOffer> OfAsync(Guid studentId, Guid? ageRangeId, CancellationToken ct)
    {
        ILookup<bool, OfferedIepService> offered = (await ReadAsync(studentId, ct))
            .ToLookup(e => e.AgeRanges.Count == 0 || e.AgeRanges.Any(r => r.Id == ageRangeId), ItemOf);
        OfferedIepService[] others = [.. offered[false]];
        return new IepServiceOffer([.. offered[true]], others, others.Length);
    }

    /// <summary>The entry when it is offered now, for whatever age; null when it is not. It cannot be deleted before the IEP that has
    /// it is saved, so it is first kept and then read.</summary>
    public async Task<PickedService?> PickAsync(Guid studentId, Guid id, CancellationToken ct)
    {
        await picked.KeepAsync([id], ct);
        return (await ReadAsync(studentId, ct)).SingleOrDefault(e => e.Id == id) is { } entry
            ? new PickedService(
                new PickedEntry(entry.Id, entry.Code, entry.NameAr, entry.NameEn), Enum.Parse<ServiceMode>(ModeOf(entry)),
                NumberOf(entry, CatalogAttributes.SessionMinutes), NumberOf(entry, CatalogAttributes.SessionsPerWeek))
            : null;
    }

    private async Task<IReadOnlyList<OfferedEntry>> ReadAsync(Guid studentId, CancellationToken ct)
    {
        CatalogBasis counts = (await basis.GetAsync([studentId], ct))[studentId];
        return await offer.GetAsync(CatalogDefinitions.Service, counts.DiagnosisIds, counts.CategoryId, ct: ct);
    }

    private static OfferedIepService ItemOf(OfferedEntry e) => new(
        e.Id, e.Code, e.NameAr, e.NameEn, ModeOf(e), NumberOf(e, CatalogAttributes.SessionMinutes), NumberOf(e, CatalogAttributes.SessionsPerWeek),
        e.IsLinked, [.. e.AgeRanges.Select(r => new IepEntry(r.Id, r.Code, r.NameAr, r.NameEn))]);

    private static string ModeOf(OfferedEntry entry) => entry.Attributes.GetProperty(CatalogAttributes.Mode).GetString()!;

    private static int? NumberOf(OfferedEntry entry, string attribute) =>
        entry.Attributes.TryGetProperty(attribute, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;
}
