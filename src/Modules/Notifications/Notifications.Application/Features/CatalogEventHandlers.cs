using BuildingBlocks.Events;
using Catalog.Contracts.OwnText;
using Identity.Contracts.Users;
using Notifications.Contracts;

namespace Notifications.Application.Features;

/// <summary>Tells the Head Supervisors that an own text waits for their decision. The text names no student and says nothing
/// of the wording: they read it in the list the link opens.</summary>
internal sealed class OwnTextWaitingNotification(IUserDirectory users, INotificationSender sender) : IIntegrationEventHandler<OwnTextWaiting>
{
    public async Task HandleAsync(OwnTextWaiting e, CancellationToken ct) =>
        await sender.SendInAppAsync(await users.GetHeadSupervisorsAsync(ct), NotificationTemplateKeys.OwnTextWaiting,
            new Dictionary<string, string>(), studentId: null, "/catalog/own-text", ct: ct);
}
