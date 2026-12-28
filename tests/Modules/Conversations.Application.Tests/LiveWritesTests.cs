using BuildingBlocks.Behaviors;
using Configuration.Contracts.Settings;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.Tests;

public sealed class LiveWritesTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>They would each ask the database who they are, to be told nothing.</summary>
    [Fact]
    public async Task WhatIsForTheOtherWriters_IsNotEvenHandedToOnesOwnSide_NorToWhoOnlyReads()
    {
        (Guid khaled, Guid huda, Guid both, Guid ahmed) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        StudentSummary student = new(Guid.CreateVersion7(), "1", "سالم", null, Guid.CreateVersion7(), StudentSummary.Active, new DateOnly(2016, 3, 10), "Male");
        IStudentDirectory students = Substitute.For<IStudentDirectory>();
        students.GetAsync([], default).ReturnsForAnyArgs([student]);
        LiveConnections connections = new(Substitute.For<IHostApplicationLifetime>(), TimeProvider.System);
        LiveConnection[] open = [.. new[] { khaled, huda, both, ahmed }.Select(u => new LiveConnection(u, Guid.CreateVersion7(), DateTimeOffset.MaxValue, () => { }))];
        foreach (LiveConnection connection in open)
        {
            connections.Open(connection);
        }

        var conversation = Conversation.Open(student.Id, "الواجبات", [Rule("guardians"), Rule("supervisors"), Rule("readers", ParticipantPermission.Read)], khaled, DateTimeOffset.UtcNow);
        LiveWrites live = new(connections, students, [new Source("guardians", [khaled, both]), new Source("supervisors", [huda, both]), new Source("readers", [ahmed])],
            new PortalReads(Substitute.For<IGuardianPortal>()), new AfterCommit(NullLogger<AfterCommit>.Instance), NullLogger<LiveWrites>.Instance);

        await live.TellOtherWritersAsync(conversation, conversation.Participants[0], new LiveEvent("typing", new object()), CancellationToken.None);
        connections.Send([khaled, huda, both, ahmed], NoChange.Instance);

        // The mark sent last is the first thing Khaled and Ahmed are handed.
        Assert.IsType<NoChange>(await open[0].NextAsync(Timeout, CancellationToken.None));
        Assert.IsType<ConversationChange>(await open[1].NextAsync(Timeout, CancellationToken.None));
        Assert.IsType<ConversationChange>(await open[2].NextAsync(Timeout, CancellationToken.None));
        Assert.IsType<NoChange>(await open[3].NextAsync(Timeout, CancellationToken.None));
    }

    [Fact]
    public async Task AChange_IsHandedToEveryoneWithWhetherThePortalIsClosed_WhichIsAskedOnce()
    {
        (Guid khaled, Guid huda) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        StudentSummary student = new(Guid.CreateVersion7(), "1", "سالم", null, Guid.CreateVersion7(), StudentSummary.Active, new DateOnly(2016, 3, 10), "Male");
        IStudentDirectory students = Substitute.For<IStudentDirectory>();
        students.GetAsync([], default).ReturnsForAnyArgs([student]);
        IGuardianPortal portal = Substitute.For<IGuardianPortal>();
        portal.IsClosedAsync(default).ReturnsForAnyArgs(true);
        LiveConnections connections = new(Substitute.For<IHostApplicationLifetime>(), TimeProvider.System);
        LiveConnection[] open = [.. new[] { khaled, khaled, huda }.Select(u => new LiveConnection(u, Guid.CreateVersion7(), DateTimeOffset.MaxValue, () => { }))];
        Array.ForEach(open, connections.Open);
        LiveWrites live = new(connections, students, [new Source("guardians", [khaled]), new Source("supervisors", [huda])],
            new PortalReads(portal), new AfterCommit(NullLogger<AfterCommit>.Instance), NullLogger<LiveWrites>.Instance);

        await live.TellAsync(student.Id, [new ParticipantPeople("guardians", null), new ParticipantPeople("supervisors", null)],
            new ConversationChange(Guid.CreateVersion7(), _ => null), CancellationToken.None);

        foreach (LiveConnection connection in open)
        {
            Assert.True((await connection.NextAsync(Timeout, CancellationToken.None))!.IsPortalClosed);
        }

        await portal.ReceivedWithAnyArgs(1).IsClosedAsync(default);
    }

    private static ParticipantRule Rule(string source, ParticipantPermission permission = ParticipantPermission.ReadAndWrite) =>
        new(source, permission, ParticipantNotification.InApp, ParticipantModeration.None);

    private sealed class Source(string key, Guid[] users) : IParticipantSource
    {
        public string Key => key;

        public string AuthorRole => key;

        public Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) => Task.FromResult(false);

        public Task<Result> MayWriteAsync(Guid studentId, CancellationToken ct) => Task.FromResult(Result.Success());

        public Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct) => Task.FromResult<IReadOnlyCollection<Guid>>(users);

        public Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) => GetUsersAsync(student, ct);
    }
}
