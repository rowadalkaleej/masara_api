using BuildingBlocks.Erasure;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Infrastructure.Persistence;

namespace Notifications.Application.Features;

/// <summary>Everything that was sent about the student, to whomever, and everything that a guardian who goes was sent. Last, because a notification can
/// name only what it is about.</summary>
internal sealed class NotificationsEraser(NotificationsDbContext db) : IStudentEraser
{
    public int Order => 10;

    public async Task EraseAsync(StudentErasure erasure, CancellationToken ct)
    {
        await AmbientTransactions.EnlistAsync(db, ct);
        Guid[] about = [.. erasure.Ids];
        Guid[] guardians = [.. erasure.Guardians.Select(g => g.UserId)];
        string[] phones = [.. erasure.Guardians.Select(g => g.Phone).OfType<string>()];
        // The deliveries, which hold the texts and the addresses too, go with them.
        await db.Notifications.Where(n => n.StudentId == erasure.StudentId || n.SubjectId != null && about.Contains(n.SubjectId.Value) || guardians.Contains(n.UserId))
            .ExecuteDeleteAsync(ct);
        await db.Codes.Where(c => phones.Contains(c.Phone)).ExecuteDeleteAsync(ct);
    }
}
