using BuildingBlocks.Pagination;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Conversations.Application.Core.Live;

/// <summary>Who is online, and when the others last were.</summary>
internal sealed class PresenceReads(
    ConversationsDbContext db, ConversationAccess access, IStudentDirectory students, PeopleReads people, ILiveConnections connections)
{
    /// <summary>The people of the other participants whose presence <paramref name="reader"/> sees, by name. Null for a
    /// participant that sees nobody's. Nobody once the student has left the school.</summary>
    public async Task<ConversationPresence[]?> SeenByAsync(Conversation conversation, Participant reader, CancellationToken ct)
    {
        if (!reader.Visibility.HasFlag(ParticipantVisibility.SeesPresence))
        {
            return null;
        }

        StudentSummary student = (await students.GetAsync([conversation.StudentId], ct)).Single();
        if (!student.IsApplicantOrEnrolled)
        {
            return [];
        }

        List<Guid> seen = [];
        await foreach ((Participant participant, IReadOnlyList<Guid> users) in access.PlaceAsync(conversation.TakingPart(), source => source.GetUsersAsync(student, ct)))
        {
            if (participant.Id != reader.Id && participant.Visibility.HasFlag(ParticipantVisibility.PresenceIsSeen))
            {
                seen.AddRange(users);
            }
        }

        Dictionary<Guid, ConversationPerson> names = await people.GetAsync(seen, ct);
        Dictionary<Guid, DateTimeOffset> last = await db.LastSeen.AsNoTracking().Where(s => seen.Contains(s.UserId)).ToDictionaryAsync(s => s.UserId, s => s.At, ct);
        return [.. seen.Select(u => names[u]).OrderBy(p => p.FullName, PersonSort.Names).Select(p =>
        {
            bool isOnline = connections.IsOnline(p.UserId);
            return new ConversationPresence(p.UserId, p.FullName, p.FullNameEn, isOnline,
                !isOnline && last.TryGetValue(p.UserId, out DateTimeOffset at) ? at : null);
        })];
    }
}
