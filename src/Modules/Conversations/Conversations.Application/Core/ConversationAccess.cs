using BuildingBlocks;
using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>Who takes part in a conversation, and as which participant. For someone who does not, the conversation does
/// not exist (404). A hidden one exists only for whoever may act on the history, and they only read it.</summary>
internal sealed class ConversationAccess(
    ConversationsDbContext db, IEnumerable<IParticipantSource> sources, IEnumerable<IWritingRule> rules, ICurrentUser currentUser)
{
    private Guid Me => currentUser.UserId ?? Guid.Empty;

    /// <summary>The conversation, tracked, and the participant the caller takes part as. For reading: a change goes through
    /// <see cref="OpenAsync"/>.</summary>
    public async Task<(Conversation Conversation, Participant Caller)?> FindAsync(Guid id, CancellationToken ct) =>
        await db.Conversations.Include(c => c.Participants).SingleOrDefaultAsync(c => c.Id == id, ct) is { } conversation
            && await (conversation.IsHidden ? ReaderOfHiddenAsync(conversation, ct) : CallerInAsync(conversation, ct)) is { } caller
                ? (conversation, caller)
                : null;

    /// <summary>The same, for someone about to change something in it: nobody changes a hidden one.</summary>
    public async Task<Result<(Conversation Conversation, Participant Caller)>> FindToChangeAsync(Guid id, CancellationToken ct) =>
        await FindAsync(id, ct) is not { } found ? ConversationsErrors.ConversationNotFound
        : found.Conversation.IsHidden ? ConversationsErrors.AlreadyHidden
        : found;

    /// <summary>The same, locked, with everything as the last change left it: two changes come one after the other, and none
    /// is made by someone whom the change before it took the conversation from. An outsider locks nothing.</summary>
    public async Task<Result<(Conversation Conversation, Participant Caller)>> OpenAsync(Guid id, CancellationToken ct)
    {
        Result<(Conversation, Participant)> found = await FindToChangeAsync(id, ct);
        return found.IsFailure ? found : await OpenFoundAsync(id, ct);
    }

    /// <summary>For whoever found it with <see cref="FindToChangeAsync"/> and did something slow in between. Nothing may be
    /// waiting to be saved: what was read before is forgotten.</summary>
    public async Task<Result<(Conversation Conversation, Participant Caller)>> OpenFoundAsync(Guid id, CancellationToken ct)
    {
        await LockAsync(id, ct);
        db.ChangeTracker.Clear();
        return await FindToChangeAsync(id, ct);
    }

    /// <summary>A row lock, held by the command's transaction.</summary>
    public async Task LockAsync(Guid id, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM conversations.conversations WHERE \"Id\" = {id} FOR UPDATE", ct);

    /// <summary>As whom the caller takes part, as long as it is not hidden. Whoever does not, but still reads, reads as
    /// the participant they were.</summary>
    public async Task<Participant?> CallerInAsync(Conversation conversation, CancellationToken ct)
    {
        await foreach ((Participant participant, IReadOnlyList<Guid> users) in PlaceAsync(conversation.TakingPart().Where(p => p.UserId is null || p.UserId == Me),
            async source => await source.IncludesCallerAsync(conversation.StudentId, ct) ? [Me] : []))
        {
            if (users.Contains(Me))
            {
                return participant;
            }
        }

        foreach (Participant participant in conversation.TakingPart().Where(p => p.UserId is null))
        {
            if (await sources.Single(s => s.Key == participant.Source).StillReadsAsync(conversation.StudentId, ct))
            {
                return participant.AsReader(ParticipantModeration.None, ParticipantVisibility.None);
            }
        }

        return null;
    }

    /// <summary>Whether the caller may hide the conversation, or move it to another student. It does not follow from the participant they take
    /// part as: one who is a guardian of the student too is placed as a guardian.</summary>
    public async Task<bool> MayActOnHistoryAsync(Conversation conversation, CancellationToken ct) =>
        !conversation.IsHidden && await HistoryKeeperAsync(conversation, ct) is not null;

    /// <summary>Whether the caller, who takes part as <paramref name="caller"/>, reads the audit. That does not follow from the participant
    /// alone either: whoever may act on the history reads what was done to it, and someone who was added keeps the audit that they
    /// read as one of a group.</summary>
    public async Task<bool> MayReadAuditAsync(Conversation conversation, Participant caller, CancellationToken ct)
    {
        if (caller.Moderation.HasFlag(ParticipantModeration.ReadsAudit) || await HistoryKeeperAsync(conversation, ct) is not null)
        {
            return true;
        }

        if (caller.UserId is null)
        {
            return false;
        }

        foreach (Participant group in conversation.TakingPart().Where(p => p.UserId is null && p.Moderation.HasFlag(ParticipantModeration.ReadsAudit)))
        {
            if (await sources.Single(s => s.Key == group.Source).IncludesCallerAsync(conversation.StudentId, ct))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether this participant can write in the conversation now, and edit and delete what they wrote.</summary>
    public async Task<Result> MayWriteAsync(Conversation conversation, Participant caller, CancellationToken ct)
    {
        if (!caller.CanWrite)
        {
            return ConversationsErrors.ReadOnly;
        }

        Result allowed = await RefusedByAsync(rules, conversation, ct);
        return allowed.IsFailure ? allowed : await sources.Single(s => s.Key == caller.Source).MayWriteAsync(conversation.StudentId, ct);
    }

    /// <summary>Whether anything else can be done to the conversation now: closing, hiding, moving, and changing the members. Asked once the caller is known to be
    /// someone who may.</summary>
    public Task<Result> MayChangeAsync(Conversation conversation, CancellationToken ct) => RefusedByAsync(rules.Where(r => r.StopsEveryChange), conversation, ct);

    /// <summary>These participants in the order they are given, each with those of the users <paramref name="ask"/> finds in its
    /// source whom it stands for. A user found in two takes part as the first, and is left out of the second. A source is asked
    /// once, and only when a participant of it is reached.</summary>
    public async IAsyncEnumerable<(Participant Participant, IReadOnlyList<Guid> Users)> PlaceAsync(
        IEnumerable<Participant> participants, Func<IParticipantSource, Task<IReadOnlyCollection<Guid>>> ask)
    {
        HashSet<Guid> placed = [];
        Dictionary<string, IReadOnlyCollection<Guid>> asked = [];
        foreach (Participant participant in participants)
        {
            if (!asked.TryGetValue(participant.Source, out IReadOnlyCollection<Guid>? found))
            {
                asked[participant.Source] = found = await ask(sources.Single(s => s.Key == participant.Source));
            }

            yield return (participant, [.. participant.People().Among(found).Where(placed.Add)]);
        }
    }

    private static async Task<Result> RefusedByAsync(IEnumerable<IWritingRule> rules, Conversation conversation, CancellationToken ct)
    {
        foreach (IWritingRule rule in rules)
        {
            if (await rule.RefusalAsync(conversation, ct) is Error refusal)
            {
                return refusal;
            }
        }

        return Result.Success();
    }

    /// <summary>Of a hidden conversation they see the messages and the audit, and nothing that goes on.</summary>
    private async Task<Participant?> ReaderOfHiddenAsync(Conversation conversation, CancellationToken ct) =>
        (await HistoryKeeperAsync(conversation, ct))?.AsReader(ParticipantModeration.ReadsAudit, ParticipantVisibility.SeesReading);

    /// <summary>The participant as one of whose people the caller may act on the history.</summary>
    private async Task<Participant?> HistoryKeeperAsync(Conversation conversation, CancellationToken ct)
    {
        foreach (Participant participant in conversation.TakingPart().Where(p => p.UserId is null))
        {
            if (await sources.Single(s => s.Key == participant.Source).MayActOnHistoryAsync(conversation.StudentId, ct))
            {
                return participant;
            }
        }

        return null;
    }
}
