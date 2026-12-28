using Configuration.Contracts.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Notifications.Application.Features;
using Notifications.Domain;
using Notifications.Infrastructure.Sending;

namespace Notifications.Application.Tests;

/// <summary>What one delivery does when its provider fails, and that it never stops the next one.</summary>
public sealed class NotificationSenderTests
{
    private const string Slow = "+966500000001";
    private const string Next = "+966500000002";

    [Fact]
    public async Task AProviderThatDoesNotAnswerInTime_HasFailed_AndTheNextPersonIsReached()
    {
        Provider provider = new((to, _) => to == Slow ? throw new TaskCanceledException("The provider took too long.") : "id");
        (Delivery slow, Delivery next) = (To(Slow), To(Next));
        NotificationSender sender = SenderOf(provider);

        await sender.TrySendAsync(slow, Channel.Sms, isForGuardian: false, CancellationToken.None);
        await sender.TrySendAsync(next, Channel.Sms, isForGuardian: false, CancellationToken.None);

        Assert.Equal((DeliveryStatus.Failed, Delivery.MaxAttempts, "The provider took too long."), (slow.Status, slow.Attempts, slow.LastError));
        Assert.Equal((DeliveryStatus.Sent, 1), (next.Status, next.Attempts));
    }

    [Fact]
    public async Task ASecondTry_IsEnough()
    {
        Delivery delivery = To(Slow);
        await SenderOf(new Provider((_, call) => call == 1 ? throw new TaskCanceledException() : "id")).TrySendAsync(delivery, Channel.Sms, isForGuardian: false, CancellationToken.None);
        Assert.Equal((DeliveryStatus.Sent, 2, null), (delivery.Status, delivery.Attempts, delivery.LastError));
    }

    [Fact]
    public async Task AHostThatStops_IsNoFailure()
    {
        using CancellationTokenSource stopping = new();
        Delivery delivery = To(Slow);
        Provider provider = new((_, _) =>
        {
            stopping.Cancel();
            throw new OperationCanceledException(stopping.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SenderOf(provider).TrySendAsync(delivery, Channel.Sms, isForGuardian: false, stopping.Token));

        Assert.Equal((DeliveryStatus.Pending, 0, 1), (delivery.Status, delivery.Attempts, provider.Calls));
    }

    [Theory]
    [InlineData(true, true, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    public async Task WhileTheGuardianPortalIsClosed_OnlyWhatIsForAGuardianIsNotSent(bool isForGuardian, bool isClosed, int sent)
    {
        Provider provider = new((_, _) => "id");
        Delivery delivery = To(Next);

        await SenderOf(provider, isClosed).TrySendAsync(delivery, Channel.Sms, isForGuardian, CancellationToken.None);

        Assert.Equal((sent == 1 ? DeliveryStatus.Sent : DeliveryStatus.PortalClosed, sent, sent, null), (delivery.Status, delivery.Attempts, provider.Calls, delivery.LastError));
    }

    private static Delivery To(string phone) => Delivery.Create(Guid.NewGuid(), Channel.Sms, phone, "s", "b", DateTimeOffset.UnixEpoch);

    /// <summary>One delivery needs neither the database nor the accounts and settings.</summary>
    private static NotificationSender SenderOf(IChannelSender provider, bool isPortalClosed = false) =>
        new(null!, null!, null!, new Portal(isPortalClosed), [provider], TimeProvider.System, null!, NullLogger<NotificationSender>.Instance);

    private sealed class Portal(bool isClosed) : IGuardianPortal
    {
        public Task<bool> IsClosedAsync(CancellationToken ct = default) => Task.FromResult(isClosed);
    }

    private sealed class Provider(Func<string, int, string?> answer) : IChannelSender
    {
        public int Calls { get; private set; }

        public bool Handles(Channel channel) => true;

        public Task<string?> SendAsync(Channel channel, string destination, string subject, string body, bool isPrivate, CancellationToken ct) =>
            Task.FromResult(answer(destination, ++Calls));
    }
}
