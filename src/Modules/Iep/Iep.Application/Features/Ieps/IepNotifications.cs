using BuildingBlocks.Events;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Notifications.Contracts;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Tells the Supervisors of the student's branch, in the app only, that there is a Draft to finish. Not the one who
/// approved the diagnosis: they know that a Draft comes of it. The module sends it itself, as Conversations does, because
/// Notifications comes before it in the order of the modules.</summary>
internal sealed class IepDraftCreatedNotification(IStudentDirectory students, IUserDirectory users, INotificationSender sender)
    : IIntegrationEventHandler<IepDraftCreated>
{
    public async Task HandleAsync(IepDraftCreated e, CancellationToken ct)
    {
        if ((await students.GetAsync([e.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return;
        }

        Guid[] supervisors = [.. (await users.GetSupervisorsOfBranchAsync(student.BranchId, ct)).Where(s => s != e.ApprovedBy)];
        await sender.SendInAppAsync(
            supervisors, NotificationTemplateKeys.IepDraftCreated,
            new Dictionary<string, string>
            {
                ["studentAr"] = student.FullNameAr,
                ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
                ["number"] = student.StudentNumber,
            },
            student.Id, $"/iep/ieps/{e.IepId}", subjectId: e.IepId, ct);
    }
}
