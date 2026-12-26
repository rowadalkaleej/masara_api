using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Core.Live;

/// <summary>Writes down when people were last seen and tells those who may know that they came or went. Of a user whose
/// presence nobody may see, nothing is written or told.</summary>
internal sealed class PresenceWrites(ConversationsDbContext db, ILiveConnections connections, IEnumerable<IPresenceSource> sources, LiveWrites live, TimeProvider clock)
{
    /// <summary>While a connection is open, how old the written time may become: what is lost when the host stops
    /// without closing its connections.</summary>
    private static readonly TimeSpan WrittenEvery = TimeSpan.FromMinutes(1);

    /// <summary>Tells that the user is online, unless that was told already.</summary>
    public async Task AnnounceAsync(Guid userId, CancellationToken ct)
    {
        if (connections.Unannounced.Contains(userId))
        {
            await TellAsync(userId, ct);
            connections.Announced(userId);
        }
    }

    /// <summary>Writes the end of the user's last connection, when this was the last.</summary>
    public async Task ClosedAsync(Guid userId, CancellationToken ct)
    {
        if (connections.LastClosedAt(userId) is { } at)
        {
            await WriteAsync([userId], at, ct);
        }
    }

    public async Task WriteOpenAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        LiveConnection[] due = [.. connections.All.Where(c => now - c.SeenLookedAt >= WrittenEvery)];
        if (due.Length == 0)
        {
            return;
        }

        await WriteAsync([.. due.Select(c => c.UserId).Distinct()], now, ct);
        foreach (LiveConnection connection in due)
        {
            connection.SeenLookedAt = now;
        }
    }

    /// <summary>Writes when a user who went offline was last seen, in case that failed when the connection ended, and tells
    /// that they are gone. Only then are they forgotten.</summary>
    public async Task GoneAsync(Guid userId, CancellationToken ct)
    {
        if (connections.Leave(userId) is { } at)
        {
            await WriteAsync([userId], at, ct);
            await TellAsync(userId, ct);
            connections.Forget(userId);
        }
    }

    /// <summary>Tells everyone who sees the user's presence. For each student and each group or added person
    /// that sees it, one conversation stands for all: who they are depends on the student, not on the conversation.</summary>
    private async Task TellAsync(Guid userId, CancellationToken ct)
    {
        List<SeenIn> seenIn = [];
        foreach (IPresenceSource source in sources)
        {
            Guid[] studentIds = [.. await source.GetStudentsAsync(userId, ct)];
            if (studentIds.Length > 0)
            {
                seenIn.AddRange(await db.Conversations.AsNoTracking()
                    .Where(c => c.HiddenAt == null && studentIds.Contains(c.StudentId)
                        && c.Participants.Any(p => p.Source == source.Key && p.RemovedAt == null && p.Visibility.HasFlag(ParticipantVisibility.PresenceIsSeen)))
                    .SelectMany(c => c.Participants.Where(p => p.RemovedAt == null && p.Visibility.HasFlag(ParticipantVisibility.SeesPresence)),
                        (c, p) => new { c.Id, c.StudentId, c.LastMessageAt, p.Source, p.UserId })
                    .GroupBy(c => new { c.StudentId, c.Source, c.UserId })
                    .Select(g => new SeenIn(g.OrderByDescending(c => c.LastMessageAt).First().Id, g.Key.StudentId, g.Key.Source, g.Key.UserId))
                    .ToListAsync(ct));
            }
        }

        foreach (IGrouping<Guid, SeenIn> about in seenIn.GroupBy(c => c.StudentId))
        {
            await live.TellAsync(about.Key, about.Select(c => new ParticipantPeople(c.Source, c.UserId)).Distinct(),
                new PresenceChange(userId, [.. about.Select(c => c.ConversationId).Distinct()]), ct);
        }
    }

    /// <summary>Of these users, only those whose presence somebody may see are written down, whether or not there is a
    /// conversation yet.</summary>
    private async Task WriteAsync(Guid[] userIds, DateTimeOffset at, CancellationToken ct)
    {
        HashSet<Guid> seen = [];
        foreach (IPresenceSource source in sources)
        {
            seen.UnionWith(await source.GetPeopleAmongAsync(userIds, ct));
        }

        if (seen.Count > 0)
        {
            Guid[] ids = [.. seen];
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO conversations.last_seen ("UserId", "At") SELECT unnest({ids}), {at}
                ON CONFLICT ("UserId") DO UPDATE SET "At" = GREATEST(last_seen."At", EXCLUDED."At")
                """, ct);
        }
    }

    private sealed record SeenIn(Guid ConversationId, Guid StudentId, string Source, Guid? UserId);
}
