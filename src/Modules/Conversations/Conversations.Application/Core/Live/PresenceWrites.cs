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

    public async Task OpenedAsync(LiveConnection connection, bool cameOnline, CancellationToken ct)
    {
        List<SeenIn> seenIn = await SeenInAsync(connection.UserId, ct);
        connection.SeenWrittenAt = seenIn.Count > 0 ? clock.GetUtcNow() : null;
        if (cameOnline)
        {
            await TellAsync(connection.UserId, seenIn, ct);
        }
    }

    /// <summary>Writes the end of the user's last connection, when this was the last.</summary>
    public async Task ClosedAsync(Guid userId, CancellationToken ct)
    {
        if (connections.LastClosedAt(userId) is { } at && (await SeenInAsync(userId, ct)).Count > 0)
        {
            await WriteAsync([userId], at, ct);
        }
    }

    public async Task WriteOpenAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        LiveConnection[] due = [.. connections.All.Where(c => now - c.SeenWrittenAt >= WrittenEvery)];
        if (due.Length == 0)
        {
            return;
        }

        await WriteAsync([.. due.Select(c => c.UserId).Distinct()], now, ct);
        foreach (LiveConnection connection in due)
        {
            connection.SeenWrittenAt = now;
        }
    }

    /// <summary>Tells of everyone who went offline since it was last asked.</summary>
    public async Task TellGoneAsync(CancellationToken ct)
    {
        foreach (Guid userId in connections.TakeGone())
        {
            await TellAsync(userId, await SeenInAsync(userId, ct), ct);
        }
    }

    /// <summary>The conversations others see the user's presence in, now.</summary>
    private async Task<List<SeenIn>> SeenInAsync(Guid userId, CancellationToken ct)
    {
        List<SeenIn> found = [];
        foreach (IPresenceSource source in sources)
        {
            Guid[] studentIds = [.. await source.GetStudentsAsync(userId, ct)];
            if (studentIds.Length > 0)
            {
                found.AddRange(await db.Conversations.AsNoTracking()
                    .Where(c => studentIds.Contains(c.StudentId)
                        && c.Participants.Any(p => p.Source == source.Key && p.Visibility.HasFlag(ParticipantVisibility.PresenceIsSeen)))
                    .OrderByDescending(c => c.LastMessageAt)
                    .Select(c => new SeenIn(c.Id, c.StudentId,
                        c.Participants.Where(p => p.Visibility.HasFlag(ParticipantVisibility.SeesPresence)).Select(p => p.Source).ToList()))
                    .ToListAsync(ct));
            }
        }

        return found;
    }

    private async Task TellAsync(Guid userId, List<SeenIn> seenIn, CancellationToken ct)
    {
        foreach (IGrouping<Guid, SeenIn> about in seenIn.GroupBy(c => c.StudentId))
        {
            await live.TellAsync(about.Key, about.SelectMany(c => c.Readers).Distinct(),
                new PresenceChange(userId, [.. about.Select(c => c.ConversationId)]), ct);
        }
    }

    private async Task WriteAsync(Guid[] userIds, DateTimeOffset at, CancellationToken ct) => await db.Database.ExecuteSqlAsync(
        $"""
        INSERT INTO conversations.last_seen ("UserId", "At") SELECT unnest({userIds}), {at}
        ON CONFLICT ("UserId") DO UPDATE SET "At" = GREATEST(last_seen."At", EXCLUDED."At")
        """, ct);

    private sealed record SeenIn(Guid ConversationId, Guid StudentId, List<string> Readers);
}