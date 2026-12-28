using BuildingBlocks.Behaviors;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Microsoft.Extensions.Logging;
using Students.Contracts;

namespace Conversations.Application.Core.Live;

/// <summary>Tells the live connections about changes. Everyone a source counts among its people is handed the change;
/// each connection then asks the exact question for its own user before it sends (see <see cref="LiveReads"/>).</summary>
internal sealed partial class LiveWrites(
    ILiveConnections connections, IStudentDirectory students, IEnumerable<IParticipantSource> sources, PortalReads portal, AfterCommit afterCommit, ILogger<LiveWrites> logger)
{
    // For the changes of one command, which are told together.
    private readonly Dictionary<(Guid StudentId, string Source), IReadOnlyCollection<Guid>> asked = [];

    /// <summary>Tells everyone who takes part, once the command has committed. For changes a client must not miss: when it cannot
    /// be found out whom to tell, every connection closes, and the clients connect again and read.</summary>
    public void TellAfterCommit(Conversation conversation, string name, object data) =>
        TellAfterCommit(conversation, _ => new LiveEvent(name, data));

    /// <param name="onLeaving">For someone who takes no part any more because of this change.</param>
    public void TellAfterCommit(Conversation conversation, Func<Participant, LiveEvent?> eventFor, ToldOnLeaving? onLeaving = null) =>
        AfterCommitOrClose(() =>
            TellAsync(conversation.StudentId, conversation.TakingPart().Select(p => p.People()), new ConversationChange(conversation.Id, eventFor, onLeaving),
                CancellationToken.None));

    /// <summary>For a change of who can reach the conversation at all. <paramref name="before"/> is who took part until then, and
    /// <paramref name="gained"/> is for those who could not reach it (see <see cref="ReachChange"/>).</summary>
    public void TellReachAfterCommit(Conversation conversation, TookPart before, LiveEvent? gained = null) => AfterCommitOrClose(async () =>
    {
        if (connections.All.Count == 0)
        {
            return;
        }

        HashSet<Guid> had = await PeopleAsync(before.StudentId, before.People, CancellationToken.None);
        HashSet<Guid> told = gained is null
            ? had
            : await PeopleAsync(conversation.StudentId, conversation.TakingPart().Select(p => p.People()), CancellationToken.None);
        LiveEvent gone = new(LiveEventNames.ConversationGone, new LiveConversationGone(conversation.Id));
        connections.Send(told.Union(had), new ReachChange(conversation.Id, had, gone, gained) { IsPortalClosed = await portal.IsClosedAsync(CancellationToken.None) });
    });

    /// <summary>Tells the others who write in the conversation: not the people of <paramref name="self"/>, nor of a participant
    /// who only reads or is one added person. They are not even handed it, unless they are among the people of another participant too.</summary>
    public Task TellOtherWritersAsync(Conversation conversation, Participant self, LiveEvent told, CancellationToken ct)
    {
        bool IsTold(Participant p) => p.Id != self.Id && p.CanWrite && p.UserId is null;
        return TellAsync(conversation.StudentId, conversation.TakingPart().Where(IsTold).Select(p => p.People()),
            new ConversationChange(conversation.Id, reader => IsTold(reader) ? told : null), ct);
    }

    /// <summary>Hands the change to these people, in conversations about the student.</summary>
    public async Task TellAsync(Guid studentId, IEnumerable<ParticipantPeople> readers, LiveChange change, CancellationToken ct)
    {
        if (connections.All.Count == 0)
        {
            return;
        }

        HashSet<Guid> people = await PeopleAsync(studentId, readers, ct);
        if (change is ConversationChange { OnLeaving: { } left })
        {
            people.Add(left.UserId);
        }

        connections.Send(people, change with { IsPortalClosed = await portal.IsClosedAsync(ct) });
    }

    private void AfterCommitOrClose(Func<Task> tell) => afterCommit.Add(async () =>
    {
        try
        {
            await tell();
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

    private async Task<HashSet<Guid>> PeopleAsync(Guid studentId, IEnumerable<ParticipantPeople> readers, CancellationToken ct)
    {
        HashSet<Guid> people = [];
        foreach (ParticipantPeople reader in readers)
        {
            string key = reader.Source;
            if (!asked.TryGetValue((studentId, key), out IReadOnlyCollection<Guid>? found))
            {
                found = (await students.GetAsync([studentId], ct)).SingleOrDefault() is { } student
                    ? await sources.Single(s => s.Key == key).GetUsersAsync(student, ct)
                    : [];
                asked[(studentId, key)] = found;
            }

            people.UnionWith(reader.Among(found));
        }

        return people;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Whom to tell of a saved change could not be found out; every live connection is closed, so that clients read again.")]
    private static partial void LogTellingFailed(ILogger logger, Exception ex);
}

/// <summary>Who took part in a conversation, noted before a change of it.</summary>
internal sealed record TookPart(Guid StudentId, IReadOnlyList<ParticipantPeople> People)
{
    public static TookPart In(Conversation conversation) => new(conversation.StudentId, [.. conversation.TakingPart().Select(p => p.People())]);
}
