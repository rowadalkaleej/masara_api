using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>What the guardians read of the sessions of an IEP that shows them. Built like <see cref="GuardianIepReads"/>, never from the answer for the
/// staff: no internal note, no note beside a result, nothing of a change, and no other status.</summary>
internal sealed class GuardianSessionReads(IepDbContext db, SessionFileReads files, IUserDirectory users)
{
    /// <summary>Whether there is a session for them to read.</summary>
    public Task<bool> AnyAsync(Guid iepId, CancellationToken ct) => Of(iepId).AnyAsync(ct);

    /// <summary>Those of the days of a term, the newest first. A session has the day it was held, or for which it was planned. One that was Not held and had
    /// no day has the one on which somebody said so. A day after the end of the IEP counts to its last one: the later terms do not list the IEP.</summary>
    /// <param name="iep">With its objectives.</param>
    /// <param name="zone">Of the branch of the student.</param>
    public async Task<PageResponse<GuardianSession>> PageAsync(
        IndividualPlan iep, TermSpan term, TimeZoneInfo zone, int page, int size, CancellationToken ct)
    {
        DateOnly lastDay = BranchDateReads.DateIn(zone, iep.EndedAt) ?? DateOnly.MaxValue;
        if (term.From > lastDay)
        {
            return PageResponse<GuardianSession>.Empty(page, size, 0);
        }

        DateOnly to = lastDay <= term.To ? DateOnly.MaxValue : term.To;
        string zoneId = zone.Id;
        var shown = Of(iep.Id).Select(s => new
        {
            s.Id,
            s.Number,
            Day = s.HeldDate ?? s.PlannedDate
                ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(s.NotHeldAt!.Value.UtcDateTime, zoneId)),
        }).Where(s => s.Day >= term.From && s.Day <= to);
        int total = await shown.CountAsync(ct);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<GuardianSession>.Empty(page, size, total);
        }

        Guid[] ids = await shown.OrderByDescending(s => s.Day).ThenByDescending(s => s.Number).ThenBy(s => s.Id).Skip(skip).Take(size)
            .Select(s => s.Id).ToArrayAsync(ct);
        Dictionary<Guid, Session> sessions = await db.Sessions.AsNoTracking().Include(s => s.Results).Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        Dictionary<Guid, SessionService> services = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToDictionaryAsync(s => s.Id, ct);
        var holders = (await users.GetManyAsync(sessions.Values.Select(s => s.HolderId).Distinct(), ct))
            .ToDictionary(u => u.Id, u => new GuardianProvider(u.FullName, u.FullNameEn));
        ILookup<Guid, SessionFile> seen = (await files.SeenByGuardians(iep.Id).Where(f => ids.Contains(f.SessionId))
            .OrderBy(f => f.AddedAt).ThenBy(f => f.Id).ToListAsync(ct)).ToLookup(f => f.SessionId);
        return new PageResponse<GuardianSession>(
            [.. ids.Select(id => sessions[id]).Select(s => ItemOf(s, services[s.SessionServiceId], holders[s.HolderId], iep.Objectives, seen[s.Id]))],
            page, size, total);
    }

    private static GuardianSession ItemOf(
        Session s, SessionService service, GuardianProvider holder, IReadOnlyList<IepObjective> objectives, IEnumerable<SessionFile> files)
    {
        IepText name = new(service.ServiceNameAr, service.ServiceNameEn);
        return s.Status == SessionStatus.Complete
            ? new GuardianSession(
                name, s.Status.ToString(), s.HeldDate, holder, s.ActualMinutes, ResultsOf(s, objectives), s.SessionNote, null, null,
                [.. files.Select(f => new GuardianSessionFile(f.Id, f.Kind.ToString(), f.FileName, f.ContentType, f.SizeBytes))])
            : new GuardianSession(name, s.Status.ToString(), null, null, null, null, null, s.PlannedDate, s.NotHeldReason.ToString(), null);
    }

    private static IReadOnlyList<GuardianSessionResult> ResultsOf(Session session, IReadOnlyList<IepObjective> objectives) =>
    [
        .. from o in IepReads.InOrder(objectives.Where(o => !o.IsPending))
           let result = session.ResultOf(o.Id)?.Value
           where result is not null
           select new GuardianSessionResult(
               new IepText(o.PerformanceAr, o.PerformanceEn), o.MeasurementType.ToString(),
               IepReads.TextOf(o.UnitAr, o.UnitEn),
               result.Score, result.Quantity, result.Correct, result.Attempts, result.ToPercentage(), result.Help?.ToString()),
    ];

    private IQueryable<Session> Of(Guid iepId) => db.Sessions.AsNoTracking().OfIep(db, iepId).Where(Session.ReadByGuardians);
}

/// <summary>For the same people as the page of the IEPs, and by its terms. When a Supervisor does not show the sessions, it is as if there were none.</summary>
internal sealed class ListGuardianSessionsHandler(IepAccess access, GuardianIepReads ieps, GuardianTermReads terms, GuardianSessionReads sessions)
    : IQueryHandler<ListGuardianSessionsQuery, PageResponse<GuardianSession>>
{
    public async Task<Result<PageResponse<GuardianSession>>> HandleAsync(ListGuardianSessionsQuery query, CancellationToken ct = default)
    {
        if (await access.OwnChildAsync(query.StudentId, ct) is not { } student)
        {
            return IepErrors.StudentNotFound;
        }

        IReadOnlyList<IndividualPlan> seen = await ieps.SeenAsync(student.Id, ct);
        if (seen.SingleOrDefault(i => i.Id == query.IepId) is not { } iep)
        {
            return IepErrors.IepNotFound;
        }

        GuardianTerms page = await terms.OfAsync(student, seen, ct);
        if (page.Find(query.TermId) is not { } term)
        {
            return IepErrors.GuardianTermNotFound;
        }

        (int number, int size) = PageResponse<GuardianSession>.Normalize(query.Page, query.PageSize);
        return GuardianPart.ShowsSessions(iep)
            ? await sessions.PageAsync(iep, term, page.Zone, number, size, ct)
            : PageResponse<GuardianSession>.Empty(number, size, 0);
    }
}

// ---- what a Supervisor lets them see

internal sealed class SetSessionGuardianViewValidator : AbstractValidator<SetSessionGuardianViewCommand>
{
    public SetSessionGuardianViewValidator() => RuleFor(c => c.IsHidden).NotNull();
}

/// <summary>An IEP that ended allows it too, as it allows <see cref="GuardianViewWrites"/>. Being hidden is no news.</summary>
internal sealed class SetSessionGuardianViewHandler(SessionEditWrites edits, SessionFileNewsWrites fileNews, TimeProvider clock)
    : ICommandHandler<SetSessionGuardianViewCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(SetSessionGuardianViewCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToChangeAsync(command.SessionId, command.ExpectedVersion, _ => null, alsoEnded: true, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Session session, IndividualPlan iep, bool isHidden) = (found.Value!.Session, found.Value.On.Iep, command.IsHidden!.Value);
        if (isHidden != session.IsHiddenFromGuardians)
        {
            session.HideFromGuardians(isHidden);
            await edits.LogAsync(found.Value, IepHistoryKind.SessionGuardianViewChanged, "sessionShown", ShownAs(isHidden), ShownAs(!isHidden), ct);
            if (GuardianPart.ShowsSessions(iep) && session.IsReadByGuardians)
            {
                edits.Tell(new IepVisiblePartsChanged(
                    Guid.CreateVersion7(), clock.GetUtcNow(), iep.Id, iep.StudentId, [GuardianPart.SessionDetailsAndNotes], edits.UserId, session.Id));
                await fileNews.OfSessionAsync(session, iep, edits.UserId, ct);
            }
        }

        return await edits.SaveAsync(found.Value, ct);

        static IepValue? ShownAs(bool value) => IepValue.Of(value ? "true" : "false");
    }
}
