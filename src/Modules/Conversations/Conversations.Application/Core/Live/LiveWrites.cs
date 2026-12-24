using BuildingBlocks.Behaviors;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Microsoft.Extensions.Logging;
using Students.Contracts;

namespace Conversations.Application.Core.Live;

/// <summary>Tells the live connections about changes. Everyone a source counts among its people is handed the change;
/// each connection then asks the exact question for its own user before it sends (see <see cref="LiveReads"/>).</summary>
internal sealed partial class LiveWrites(
    ILiveConnections connections, IStudentDirectory students, IEnumerable<IParticipantSource> sources, AfterCommit afterCommit, ILogger<LiveWrites> logger)
{
    // For the changes of one command, which are told together.
    private readonly Dictionary<(Guid StudentId, string Source), IReadOnlyCollection<Guid>> asked = [];

    /// <summary>Tells everyone who takes part, once the command has committed. For changes a client must not miss: when it cannot
    /// be found out whom to tell, every connection closes, and the clients connect again and read.</summary>
    public void TellAfterCommit(Conversation conversation, string name, object data) =>
        TellAfterCommit(conversation, _ => new LiveEvent(name, data));

    public void TellAfterCommit(Conversation conversation, Func<Participant, LiveEvent?> eventFor) =>
        afterCommit.Add(async () =>
        {
            try
            {
                await TellAsync(conversation.StudentId, conversation.Participants.Select(p => p.Source),
                    new ConversationChange(conversation.Id, eventFor), CancellationToken.None);
            }
            catch (Exception ex)
            {
                LogTellingFailed(logger, ex);
                foreach (LiveConnection connection in connections.All)
                {
                    connections.Close(connection);
                }
            }
        });

    /// <summary>Tells the others who write in the conversation: not the people of <paramref name="self"/>, nor of a participant
    /// who only reads. They are not even handed it, unless they are among the people of another participant too.</summary>
    public Task TellOtherWritersAsync(Conversation conversation, Participant self, LiveEvent told, CancellationToken ct)
    {
        bool IsTold(Participant p) => p.Id != self.Id && p.CanWrite;
        return TellAsync(conversation.StudentId, conversation.Participants.Where(IsTold).Select(p => p.Source),
            new ConversationChange(conversation.Id, reader => IsTold(reader) ? told : null), ct);
    }

    /// <summary>Hands the change to the people of these sources, in conversations about the student.</summary>
    public async Task TellAsync(Guid studentId, IEnumerable<string> sourceKeys, LiveChange change, CancellationToken ct)
    {
        if (connections.All.Count == 0)
        {
            return;
        }

        HashSet<Guid> people = [];
        foreach (string key in sourceKeys)
        {
            if (!asked.TryGetValue((studentId, key), out IReadOnlyCollection<Guid>? found))
            {
                found = (await students.GetAsync([studentId], ct)).SingleOrDefault() is { } student
                    ? await sources.Single(s => s.Key == key).GetUsersAsync(student, ct)
                    : [];
                asked[(studentId, key)] = found;
            }

            people.UnionWith(found);
        }

        connections.Send(people, change);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Whom to tell of a saved change could not be found out; every live connection is closed, so that clients read again.")]
    private static partial void LogTellingFailed(ILogger logger, Exception ex);
}
