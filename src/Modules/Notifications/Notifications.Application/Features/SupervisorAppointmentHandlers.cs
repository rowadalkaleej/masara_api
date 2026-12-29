using BuildingBlocks.Events;
using Identity.Contracts.Access;
using Identity.Contracts.Users;
using Notifications.Contracts;
using Organization.Contracts.Directory;
using K = Notifications.Contracts.NotificationTemplateKeys;

namespace Notifications.Application.Features;

/// <summary>What is told about the appointment of a Supervisor, in the app only. Each time it is asked what still waits, so it
/// does not matter in which order the events come.</summary>
internal sealed class SupervisorAppointmentMessages(
    IUserDirectory users, IBranchDirectory branches, INotificationSender sender, INotificationMarks marks)
{
    /// <summary>The home page of a Branch Manager leads to what waits for them.</summary>
    private const string ToDecide = "/home";

    public async Task AskAsync(SupervisorAppointmentAsked e, CancellationToken ct)
    {
        if ((await users.GetWaitingAppointmentsAsync(ct)).Contains(e.AppointmentId))
        {
            await sender.SendInAppAsync([.. (await users.GetManagersOfBranchAsync(e.BranchId, ct)).Where(m => m != e.AskedBy)],
                K.SupervisorAppointmentAsked, await DataAsync(e.UserId, e.BranchId, e.AskedBy, ct), studentId: null, ToDecide, e.AppointmentId, ct: ct);
        }
    }

    public async Task TellOutcomeAsync(SupervisorAppointmentDecided e, CancellationToken ct)
    {
        if (e.AskedBy == e.DecidedBy)
        {
            return;
        }

        Dictionary<string, string> data = await DataAsync(e.UserId, e.BranchId, e.DecidedBy, ct);
        data["reason"] = e.Reason ?? string.Empty;
        await sender.SendInAppAsync([e.AskedBy], e.IsApproved ? K.SupervisorAppointmentApproved : K.SupervisorAppointmentDeclined, data,
            studentId: null, $"/identity/users/{e.UserId}", e.AppointmentId, ct: ct);
    }

    /// <summary>For everyone who was told, also who is not Branch Manager there any more.</summary>
    public async Task MarkHandledAsync(CancellationToken ct) =>
        await marks.MarkHandledExceptAsync(K.SupervisorAppointmentAsked, ToDecide, await users.GetWaitingAppointmentsAsync(ct), ct);

    private async Task<Dictionary<string, string>> DataAsync(Guid userId, Guid branchId, Guid by, CancellationToken ct)
    {
        var people = (await users.GetManyAsync([userId, by], ct)).ToDictionary(u => u.Id);
        BranchSummary? branch = await branches.GetAsync(branchId, ct);
        UserSummary? user = people.GetValueOrDefault(userId);
        UserSummary? actor = people.GetValueOrDefault(by);
        return new Dictionary<string, string>
        {
            ["userAr"] = user?.FullName ?? string.Empty,
            ["userEn"] = user?.FullNameEn ?? user?.FullName ?? string.Empty,
            ["byAr"] = actor?.FullName ?? string.Empty,
            ["byEn"] = actor?.FullNameEn ?? actor?.FullName ?? string.Empty,
            ["branchAr"] = branch?.NameAr ?? string.Empty,
            ["branchEn"] = branch?.NameEn ?? string.Empty,
        };
    }
}

internal sealed class SupervisorAppointmentAskedNotification(SupervisorAppointmentMessages messages) : IIntegrationEventHandler<SupervisorAppointmentAsked>
{
    public Task HandleAsync(SupervisorAppointmentAsked e, CancellationToken ct) => messages.AskAsync(e, ct);
}

internal sealed class SupervisorAppointmentDecidedNotification(SupervisorAppointmentMessages messages) : IIntegrationEventHandler<SupervisorAppointmentDecided>
{
    public async Task HandleAsync(SupervisorAppointmentDecided e, CancellationToken ct)
    {
        await messages.MarkHandledAsync(ct);
        await messages.TellOutcomeAsync(e, ct);
    }
}

internal sealed class SupervisorAppointmentWithdrawnHandler(SupervisorAppointmentMessages messages) : IIntegrationEventHandler<SupervisorAppointmentWithdrawn>
{
    public Task HandleAsync(SupervisorAppointmentWithdrawn e, CancellationToken ct) => messages.MarkHandledAsync(ct);
}
