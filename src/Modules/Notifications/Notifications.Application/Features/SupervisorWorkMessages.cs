using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Diagnosis.Contracts;
using Diagnosis.Contracts.SupervisorWork;
using Microsoft.EntityFrameworkCore;
using Notifications.Infrastructure.Persistence;
using K = Notifications.Contracts.NotificationTemplateKeys;

namespace Notifications.Application.Features;

/// <summary>What the Supervisors are told about the diagnosis of a student, until one of them deals with it. The notification
/// keeps what it is about, and each time it is asked what still waits: so it does not matter in which order the events come, or
/// how often.</summary>
internal sealed class SupervisorWorkMessages(NotificationsDbContext db, DiagnosisMessages messages, ISupervisorWork work, TimeProvider clock)
{
    private static readonly IReadOnlyDictionary<SupervisorWorkKind, string> Keys = new Dictionary<SupervisorWorkKind, string>
    {
        [SupervisorWorkKind.Referral] = K.ReferralSubmitted,
        [SupervisorWorkKind.GuardianUpload] = K.ReportUploaded,
        [SupervisorWorkKind.SubmittedDiagnosis] = K.EducationalDiagnosisSubmitted,
        [SupervisorWorkKind.ExpectedReport] = K.ReportExpected,
        [SupervisorWorkKind.ReviewDate] = K.ReviewDateReached,
        [SupervisorWorkKind.ReDiagnosisDue] = K.ReDiagnosisDue,
        [SupervisorWorkKind.AddedMedicalDiagnosis] = K.MedicalDiagnosisAdded,
        [SupervisorWorkKind.SectionsToReassign] = K.SectionsToReassign,
    };

    /// <summary>To the Supervisors of the student's branch, without <paramref name="actor"/>, who knows. Nobody is told of what was
    /// dealt with before the message went out.</summary>
    public async Task TellAsync(Guid studentId, WaitingWork about, string link, CancellationToken ct, Guid? actor = null)
    {
        if ((await work.GetWaitingAsync(studentId, ct)).Contains(about))
        {
            await messages.ToSupervisorsAsync(studentId, Keys[about.Kind], link, about.SubjectId, ct, actor);
        }
    }

    /// <summary>Marks what they were told about the student and does not wait any more as handled. For everyone who was told: the
    /// student may have moved to another branch since. Of one without a subject, sent before they were kept, nobody can tell what it
    /// is about: it stays as it is.</summary>
    public async Task MarkHandledAsync(Guid studentId, CancellationToken ct)
    {
        await AmbientTransactions.EnlistAsync(db, ct);
        string[] keys = [.. Keys.Values];
        var told = await db.Notifications.Where(n => n.StudentId == studentId && n.SubjectId != null && n.HandledAt == null && keys.Contains(n.TemplateKey))
            .Select(n => new { n.Id, n.TemplateKey, n.SubjectId }).ToListAsync(ct);
        if (told.Count == 0)
        {
            return;
        }

        var waiting = (await work.GetWaitingAsync(studentId, ct)).Select(w => (Keys[w.Kind], (Guid?)w.SubjectId)).ToHashSet();
        Guid[] handled = [.. told.Where(n => !waiting.Contains((n.TemplateKey, n.SubjectId))).Select(n => n.Id)];
        DateTimeOffset now = clock.GetUtcNow();
        await db.Notifications.Where(n => handled.Contains(n.Id) && n.HandledAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.HandledAt, now), ct);
    }
}

internal sealed class SupervisorWorkChangedHandler(SupervisorWorkMessages messages) : IIntegrationEventHandler<SupervisorWorkChanged>
{
    public Task HandleAsync(SupervisorWorkChanged e, CancellationToken ct) => messages.MarkHandledAsync(e.StudentId, ct);
}
