using Catalog.Contracts.SessionForms;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Infrastructure;

internal sealed class SessionFormUsage(IepDbContext db) : ISessionFormUsage
{
    /// <summary>An IEP has a form once, so its rows are the IEPs.</summary>
    public Task<int> CountRunningIepsAsync(Guid sessionFormId, CancellationToken ct = default) =>
        db.SessionForms.CountAsync(f => f.SessionFormId == sessionFormId && db.Ieps.Any(i => i.Id == f.IepId && i.Status == IepStatus.Active), ct);
}
