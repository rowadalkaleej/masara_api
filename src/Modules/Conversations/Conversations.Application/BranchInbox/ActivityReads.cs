using BuildingBlocks.Files;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Iep.Contracts;
using Iep.Contracts.Ieps;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.BranchInbox;

/// <summary>The activities of a conversation, and the lines about their done marks.</summary>
internal sealed record ActivitiesShown(ActivityRequestDetails Details, IReadOnlyList<ConversationLine> Lines);

/// <summary>The activities of an activity request as they are returned.</summary>
internal sealed class ActivityReads(ConversationsDbContext db, PeopleReads people, IFamilyActivities families)
{
    /// <summary>For someone who takes part as <paramref name="caller"/>; null when the conversation is of another kind.</summary>
    public async Task<ActivitiesShown?> InAsync(Conversation conversation, Participant caller, CancellationToken ct)
    {
        if (await db.ActivityRequests.AsNoTracking().Include(r => r.Activities).ThenInclude(a => a.Marks)
            .SingleOrDefaultAsync(r => r.ConversationId == conversation.Id, ct) is not { } request)
        {
            return null;
        }

        bool isActive = (await families.WhichAreActiveAsync([request.IepId], ct)).Count > 0;
        Dictionary<Guid, ConversationPerson> named = await NamesAsync(request.Activities, ct);
        return new ActivitiesShown(
            new ActivityRequestDetails(
                [.. request.Activities.OrderBy(a => a.Position).Select(a => ItemOf(a, named))],
                CanMark: isActive && caller.CanWrite && ActivityRequest.MayBeMarkedBy(caller), IsIepEnded: !isActive),
            [.. request.Activities.SelectMany(a => a.Marks.SelectMany(m => LinesOf(a, m, named)))]);
    }

    public async Task<ActivityItem> OneAsync(RequestedActivity activity, CancellationToken ct) => ItemOf(activity, await NamesAsync([activity], ct));

    private static ActivityItem ItemOf(RequestedActivity a, Dictionary<Guid, ConversationPerson> named) => new(
        a.Id, a.ObjectiveId, ObjectiveOf(a), new ConversationText(a.InstructionAr, a.InstructionEn), a.DueOn,
        a.Done is { } done ? new ActivityDoneMark(done.Id, named.GetValueOrDefault(done.MarkedBy), done.MarkedAt, done.Note, PhotoOf(done)) : null);

    private static IEnumerable<ConversationLine> LinesOf(RequestedActivity a, DoneMark m, Dictionary<Guid, ConversationPerson> named)
    {
        yield return new ConversationLine(
            $"{m.Id}-done", "ActivityDone", null, named.GetValueOrDefault(m.MarkedBy), m.MarkedAt,
            m.RemovedAt is null
                ? new ConversationLineActivity(a.Id, ObjectiveOf(a), m.Note, PhotoOf(m))
                : new ConversationLineActivity(a.Id, ObjectiveOf(a), null, null));
        if (m.RemovedAt is { } at)
        {
            yield return new ConversationLine(
                $"{m.Id}-undone", "ActivityUndone", null, named.GetValueOrDefault(m.RemovedBy!.Value), at, new ConversationLineActivity(a.Id, ObjectiveOf(a), null, null));
        }
    }

    private static ConversationText ObjectiveOf(RequestedActivity a) => new(a.ObjectiveAr, a.ObjectiveEn);

    private static ConversationAttachment? PhotoOf(DoneMark m) => m.PhotoStorageKey is null
        ? null
        : new ConversationAttachment(m.Id, m.PhotoName!, m.PhotoContentType!, nameof(AttachmentKind.Image), m.PhotoSize!.Value);

    private Task<Dictionary<Guid, ConversationPerson>> NamesAsync(IEnumerable<RequestedActivity> activities, CancellationToken ct)
    {
        Guid[] ids = [.. activities.SelectMany(a => a.Marks).SelectMany(m => new[] { m.MarkedBy, m.RemovedBy }).OfType<Guid>().Distinct()];
        return ids.Length == 0 ? Task.FromResult(new Dictionary<Guid, ConversationPerson>()) : people.GetAsync(ids, ct);
    }
}

/// <summary>The photos of the done marks that stand.</summary>
internal sealed class DoneMarkPhotosSource(ConversationsDbContext db) : IAttachmentSource
{
    public Task<FoundAttachment?> FindAsync(Guid conversationId, Guid attachmentId, CancellationToken ct) =>
        db.ActivityRequests.AsNoTracking().Where(r => r.ConversationId == conversationId)
            .SelectMany(r => r.Activities).SelectMany(a => a.Marks)
            .Where(m => m.Id == attachmentId && m.RemovedAt == null && m.PhotoStorageKey != null)
            .Select(m => new FoundAttachment(m.PhotoStorageKey!, m.PhotoName!))
            .SingleOrDefaultAsync(ct);
}

/// <summary>The done marks as the IEP shows them. Those in a hidden conversation are left out, like all that is in it.</summary>
internal sealed class FamilyDoneMarks(ConversationsDbContext db, IFileStorage storage) : IFamilyDoneMarks
{
    public async Task<IReadOnlyList<FamilyDoneMark>> GetAsync(IReadOnlyCollection<Guid> iepIds, CancellationToken ct = default) =>
        (await ShownOn(iepIds).OrderByDescending(x => x.Mark.MarkedAt).ThenByDescending(x => x.Mark.Id).ToListAsync(ct))
            .ConvertAll(x => new FamilyDoneMark(
                x.Mark.Id, x.IepId, x.Activity.ObjectiveId, new IepText(x.Activity.ObjectiveAr, x.Activity.ObjectiveEn),
                new IepText(x.Activity.InstructionAr, x.Activity.InstructionEn), x.Mark.MarkedBy, x.Mark.MarkedAt, x.Mark.Note, x.Mark.PhotoName));

    public async Task<FamilyPhoto?> OpenPhotoAsync(Guid iepId, Guid doneMarkId, CancellationToken ct = default) =>
        await ShownOn([iepId]).Where(x => x.Mark.Id == doneMarkId).Select(x => x.Mark).SingleOrDefaultAsync(ct) is { PhotoStorageKey: { } key } mark
            && await storage.OpenReadAsync(key, ct) is { } opened
                ? new FamilyPhoto(opened.Content, opened.ContentType, mark.PhotoName!)
                : null;

    private IQueryable<Shown> ShownOn(IReadOnlyCollection<Guid> iepIds) =>
        from request in db.ActivityRequests.AsNoTracking()
        where iepIds.Contains(request.IepId) && db.Conversations.Any(c => c.Id == request.ConversationId && c.HiddenAt == null)
        from activity in request.Activities
        from mark in activity.Marks
        where mark.RemovedAt == null
        select new Shown { IepId = request.IepId, Activity = activity, Mark = mark };

    private sealed class Shown
    {
        public required Guid IepId { get; init; }
        public required RequestedActivity Activity { get; init; }
        public required DoneMark Mark { get; init; }
    }
}
