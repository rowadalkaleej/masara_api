using Configuration.Contracts.Settings;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Identity.Contracts.Parents;
using Identity.Contracts.Sessions;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace Conversations.Application.Tests;

public sealed class SignInWritesTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhileThePortalIsClosed_WhoeverIsOnlyAGuardianIsCutOff_AndEachQuestionIsAskedOnceForAll(bool isClosed)
    {
        (Guid khaled, Guid hind, Guid huda) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        IGuardianPortal portal = Substitute.For<IGuardianPortal>();
        portal.IsClosedAsync(default).ReturnsForAnyArgs(isClosed);
        IOnlyGuardians onlyGuardians = Substitute.For<IOnlyGuardians>();
        onlyGuardians.AmongAsync([], default).ReturnsForAnyArgs(new HashSet<Guid> { khaled, hind });
        LiveConnections connections = new(Substitute.For<IHostApplicationLifetime>(), TimeProvider.System);
        LiveConnection[] open = [.. new[] { khaled, khaled, hind, huda }.Select(u => new LiveConnection(u, Guid.CreateVersion7(), DateTimeOffset.MaxValue, () => { }))];
        Array.ForEach(open, connections.Open);
        SignInWrites signIns = new(connections, Substitute.For<IUserSessionState>(), new PortalReads(portal), onlyGuardians, TimeProvider.System);

        await signIns.EndWithPortalAsync(CancellationToken.None);

        Assert.Equal([isClosed, isClosed, isClosed, false], open.Select(c => c.IsClosed));
        await portal.ReceivedWithAnyArgs(1).IsClosedAsync(default);
        await onlyGuardians.ReceivedWithAnyArgs(isClosed ? 1 : 0).AmongAsync([], default);
    }

    [Fact]
    public async Task WhileNobodyIsConnected_NothingIsAsked()
    {
        IGuardianPortal portal = Substitute.For<IGuardianPortal>();
        LiveConnections connections = new(Substitute.For<IHostApplicationLifetime>(), TimeProvider.System);
        SignInWrites signIns = new(connections, Substitute.For<IUserSessionState>(), new PortalReads(portal), Substitute.For<IOnlyGuardians>(), TimeProvider.System);

        await signIns.EndWithPortalAsync(CancellationToken.None);

        await portal.DidNotReceiveWithAnyArgs().IsClosedAsync(default);
    }
}
