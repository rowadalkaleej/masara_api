using BuildingBlocks.Behaviors;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Students.Contracts;

namespace Conversations.Application.Core.Live;

/// <summary>Tells the live connections about changes. Everyone a source counts among its people is handed the change;
/// each connection then asks the exact question for its own user before it sends (see <see cref="LiveReads"/>).</summary>
internal sealed class LiveWrites(ILiveConnections connections, IStudentDirectory students, IEnumerable<IParticipantSource> sources, AfterCommit afterCommit)
{
    // For the changes of one command, which are told together.
    private readonly Dictionary<(Guid StudentId, string Source), IReadOnlyCollection<Guid>> asked = [];

    /// <summary>Tells everyone who takes part, once the command has committed.</summary>
    public void TellAfterCommit(Conversation conversation, string name, object data) =>
        TellAfterCommit(conversation, _ => new LiveEvent(name, data));

    public void TellAfterCommit(Conversation conversation, Func<Participant, LiveEvent?> eventFor) =>
        afterCommit.Add(() => TellAsync(conversation, eventFor, CancellationToken.None));

    public Task TellAsync(Conversation conversation, Func<Participant, LiveEvent?> eventFor, CancellationToken ct) =>
        TellAsync(conversation.StudentId, conversation.Participants.Select(p => p.Source), new ConversationChange(conversation.Id, eventFor), ct);

    /// <summary>Tells everyone but the people of <paramref name="self"/>. They are not even handed it, unless they are among
    /// the people of another participant too.</summary>
    public Task TellOthersAsync(Conversation conversation, Participant self, LiveEvent told, CancellationToken ct) =>
        TellAsync(conversation.StudentId, conversation.Participants.Where(p => p.Id != self.Id).Select(p => p.Source),
            new ConversationChange(conversation.Id, reader => reader.Id == self.Id ? null : told), ct);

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
}
