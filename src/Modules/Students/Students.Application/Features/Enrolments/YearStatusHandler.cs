using BuildingBlocks.Events;
using Education.Contracts.Calendar;
using Microsoft.EntityFrameworkCore;
using Students.Domain.Enrolments;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Enrolments;

/// <summary>Completes the enrolments of a year that was closed, and lets them run again when it is reopened. Nothing else changes: the
/// students have not left, so their status and the sign-in of their guardians stay.</summary>
internal sealed class YearStatusHandler(StudentsDbContext db, EnrolmentReads reads) : IIntegrationEventHandler<AcademicYearStatusChanged>
{
    public async Task HandleAsync(AcademicYearStatusChanged e, CancellationToken ct)
    {
        bool open = await reads.KeepYearAsync(e.AcademicYearId, ct);
        EnrolmentStatus from = open ? EnrolmentStatus.Completed : EnrolmentStatus.Enrolled;
        foreach (Enrolment enrolment in await db.Enrolments.Where(x => x.AcademicYearId == e.AcademicYearId && x.Status == from).ToListAsync(ct))
        {
            if (open)
            {
                enrolment.Reopen();
            }
            else
            {
                enrolment.Complete();
            }
        }
    }
}
