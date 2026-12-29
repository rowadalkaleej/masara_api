using System.Globalization;
using BuildingBlocks.Events;
using Iep.Contracts.Schedules;
using Notifications.Contracts;

namespace Iep.Application.Features.Schedules;

internal static class ClassScheduleLinks
{
    /// <summary>The page of the teacher's own sessions. The week tells the messages of two weeks apart.</summary>
    /// <param name="firstDay">Of the week.</param>
    public static string To(DateOnly firstDay) => $"/iep/sessions?week={TextOf(firstDay)}";

    public static string TextOf(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Tells each teacher once, with their own number of sessions, also when they approved it themselves.</summary>
internal sealed class ClassScheduleApprovedNotification(INotificationSender sender) : IIntegrationEventHandler<ClassScheduleApproved>
{
    public async Task HandleAsync(ClassScheduleApproved e, CancellationToken ct)
    {
        foreach ((Guid teacher, int sessions) in e.TeacherIds.Zip(e.SessionCounts))
        {
            await sender.SendAsync(
                [teacher], NotificationTemplateKeys.ClassScheduleApproved,
                new Dictionary<string, string>
                {
                    ["from"] = ClassScheduleLinks.TextOf(e.FirstDay), ["to"] = ClassScheduleLinks.TextOf(e.LastDay),
                    ["count"] = sessions.ToString(CultureInfo.InvariantCulture),
                },
                null, ClassScheduleLinks.To(e.FirstDay), ct: ct);
        }
    }
}

/// <summary>Tells the teachers concerned, but not who made the change. Who did not read the last one about this week gets no other: it leads to the same
/// sessions.</summary>
internal sealed class ClassScheduleChangedNotification(INotificationSender sender) : IIntegrationEventHandler<ClassScheduleChanged>
{
    public Task HandleAsync(ClassScheduleChanged e, CancellationToken ct) => sender.SendInAppUnlessUnreadAsync(
        [.. e.TeacherIds.Where(t => t != e.By)], NotificationTemplateKeys.ClassScheduleChanged,
        new Dictionary<string, string> { ["from"] = ClassScheduleLinks.TextOf(e.FirstDay) }, ClassScheduleLinks.To(e.FirstDay), ct: ct);
}
