using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class ListStudentIepsHandler(IepAccess access, IepStepReads steps, NextStepReads next)
    : IQueryHandler<ListStudentIepsQuery, IReadOnlyList<IepSummary>>
{
    public async Task<Result<IReadOnlyList<IepSummary>>> HandleAsync(ListStudentIepsQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToStudentAsync(query.StudentId, ct);
        if (rights.Right == IepRight.None)
        {
            return IepErrors.StudentNotFound;
        }

        List<IndividualPlan> ieps = [.. (await steps.AllOfAsync(query.StudentId, ct)).OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id)];
        IReadOnlyDictionary<Guid, IepSteps> can = await steps.OfAsync(rights, ieps, ct);
        bool canMakeNewDraft = ieps.Count > 0 && rights.Right == IepRight.Change && (await next.DiagnosisForDraftAsync(rights.Student!, ieps, ct)).IsSuccess;
        return ieps.ConvertAll(i => IepReads.SummaryOf(i, canMakeNewDraft && i == ieps[0], can[i.Id]));
    }
}

internal sealed class GetIepHandler(IepAccess access, IepReads ieps) : IQueryHandler<GetIepQuery, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(GetIepQuery query, CancellationToken ct = default) =>
        await access.ToIepAsync(query.Id, ct) is { Right: not IepRight.None } may ? await ieps.ItemAsync(query.Id, may, ct) : IepErrors.IepNotFound;
}

internal sealed class GetIepHistoryHandler(IepDbContext db, IepAccess access, IepReads ieps) : IQueryHandler<GetIepHistoryQuery, PageResponse<IepHistoryItem>>
{
    public async Task<Result<PageResponse<IepHistoryItem>>> HandleAsync(GetIepHistoryQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (rights.Right == IepRight.None)
        {
            return IepErrors.IepNotFound;
        }

        (int page, int size) = PageResponse<IepHistoryItem>.Normalize(query.Page, query.PageSize);
        IQueryable<IepHistoryEntry> history = db.History.AsNoTracking()
            .Where(h => h.IepId == query.Id && (rights.MayReadDraftReports || !IepHistoryEntry.OfDraftReports.Contains(h.Kind)));
        if (rights.Right != IepRight.Change)
        {
            // Who reads a Draft session is the rule of StudentIepRights.MayRecord.
            IQueryable<Session> held = db.Sessions.Where(Session.HeldBy(rights.MemberId ?? Guid.Empty));
            history = history.Where(h => h.DraftSessionId == null || db.Sessions.Any(s => s.Id == h.DraftSessionId && s.SignedAt != null)
                || held.Any(s => s.Id == h.DraftSessionId));
        }

        int total = await history.CountAsync(ct);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<IepHistoryItem>.Empty(page, size, total);
        }

        List<IepHistoryEntry> entries = await history.OrderByDescending(h => h.DoneAt).ThenByDescending(h => h.Id).Skip(skip).Take(size).ToListAsync(ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(entries.Select(h => h.DoneBy).OfType<Guid>(), ct);
        return new PageResponse<IepHistoryItem>(
        [
            .. entries.Select(h => new IepHistoryItem(
                h.Id, h.Kind.ToString(), h.DoneBy is { } by ? people.GetValueOrDefault(by) : null, h.DoneAt,
                [.. h.ReadChanges().Select(c => new IepHistoryChange(c.Field, ValueOf(c.Before), ValueOf(c.After), ValueOf(c.Of)))])),
        ], page, size, total);
    }

    private static IepHistoryValue? ValueOf(IepValue? value) => value is null ? null : new IepHistoryValue(value.Value, value.Ar, value.En);
}
